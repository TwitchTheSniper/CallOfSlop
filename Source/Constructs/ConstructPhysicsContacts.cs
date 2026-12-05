using System.Numerics;
using System.Runtime.InteropServices;

namespace CallOfSlop;

/// <summary>
/// Contacts (docs/sandbox/CONSTRUCTS.md, "Compound collision"): every solid piece of a moving construct against the map, the
/// ground and other constructs, through each rigid group's tree (<see cref="ConstructCollider"/>) and the narrow phase
/// (<see cref="ConstructNarrow"/>). A contact on a piece beyond a joint carries that joint's chain, as ever. Points are
/// reduced per rigid group to the few that hold the shape up, so a capital hull on a floor costs what a crate costs.
/// </summary>
public static partial class ConstructPhysics
{
    /// <summary>What every contact allows beyond this tick's travel (m): pieces this close make contact points.</summary>
    public const float Skin = 0.02f;

    /// <summary>
    /// The most a body's own travel in one tick widens its look for the world's shapes, ground, trees and rocks (m: 12 km/s). 2026-11-24:
    /// Material Bundles riding in a hauler that went on the ledger were carried at its leg's pace (1.6 million m/s) and each tick gathered a
    /// 54 km box of the planet's flora and shapes: 0.5-3.2 s ticks for 7.7 s in Sean's world. Past this a body tunnels rather than stalls the game.
    /// </summary>
    internal const float MaxSweep = 200f;

    private const float WorldFriction = 0.7f, BodyFriction = 0.6f;
    private const int MaxCand = 4096;
    private const int KeepPerNormal = 9; // the deepest and the eight furthest round it
    private const float ClusterDot = 0.95f;
    // (a point further off along its normal counts this much less far out per metre of gap: a fast piece over a thin plate with
    // a floor under it kept the floor's speculative corners and only the plate's deepest point, which spun it through; 2026-11-27)
    private const float NearFirst = 4f;
    private const float MaxGroundDepth = 1f; // a piece further than this behind a sheet of ground has gone through it, or never met it
    private const int BigFootprintCells = 900; // a group over more ground cells than this asks for them leaf by leaf

    private static readonly CPoint[] _cand = new CPoint[MaxCand];
    private static readonly int[] _leafBuf = new int[1 << 16]; // (a capital deck on a floor: every piece of its underside)
    private static readonly int[] _pairBuf = new int[1 << 17];
    private static readonly int[] _cluster = new int[MaxCand];
    private static readonly bool[] _keepFlag = new bool[MaxCand];
    private static readonly List<ContactShape> _gather = new(1024);
    private static readonly ConstructNarrow.Shape _sa = new(), _sb = new();
    private static readonly QueryFilter ShapesFilter = new(QueryLayers.World & ~QueryLayers.Trunks & ~QueryLayers.Terrain);
    private static readonly QueryFilter GroundFilter = new(QueryLayers.Terrain);

    /// <summary>The stepping world's clearings (set each step by ConstructPhysics.Step): trunks inside a base don't count.</summary>
    internal static PlanetClearings? FloraClear;

    /// <summary>A world's table (made at its first step, so no later tick allocates).</summary>
    private static WarmEntry[] WarmOf(ConstructWorld w) => w.WarmTable ??= new WarmEntry[WarmSize];

    /// <summary>
    /// Last tick's normal impulses, by contact (a body pair and a spot on the first body): the solver starts from them, so a
    /// stack carries its weight from the first pass. One table a world. Not the friction: carried over, a stack's small
    /// sways fed themselves until it fell; friction is settled afresh each tick.
    /// </summary>
    internal struct WarmEntry
    {
        public ulong Key;
        public uint Tick;
        public float Jn;
    }

    private const int WarmSize = 1 << 14;
    private static WarmEntry[] _warm = [];
    private static uint _warmTick;

    private static ulong WarmKey(int idA, int idB, int seg, Vector3 local)
    {
        const float Grid = 0.05f, Offset = 0.025f;
        var x = (int)MathF.Floor((local.X + Offset) / Grid);
        var y = (int)MathF.Floor((local.Y + Offset) / Grid);
        var z = (int)MathF.Floor((local.Z + Offset) / Grid);
        var h = ((ulong)(uint)idA + 1) * 0x9E3779B97F4A7C15UL;
        h = (h ^ (h >> 29) ^ (ulong)(uint)(idB + 2)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 32) ^ (ulong)(uint)seg) * 0x94D049BB133111EBUL;
        h = (h ^ (h >> 29) ^ (uint)x) * 0x9E3779B97F4A7C15UL;
        h = (h ^ (h >> 32) ^ (uint)y) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 29) ^ (uint)z) * 0x94D049BB133111EBUL;
        h ^= h >> 31;
        return h == 0 ? 1 : h;
    }

    private static void WarmStart(float dt)
    {
        var mask = _warm.Length - 1;
        if (mask < 0)
            return;
        // (before any of them pushes: closing faster than resting things do)
        var hit = -2f * GravityAccel * dt - 0.5f;
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Key != 0)
                ct.Hit = Vector3.Dot(Rel(ct), ct.Normal) < hit;
        }
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Key == 0 || ct.MassN <= 0)
                continue;
            for (var probe = 0; probe < 4; probe++)
            {
                ref readonly var e = ref _warm[(int)(ct.Key + (ulong)probe) & mask];
                if (e.Key != ct.Key)
                    continue;
                if (e.Tick == _warmTick - (Pass == 2 ? ConstructFar.Every : 1u)) // (a far body's last step was its rate's ticks ago: ConstructFar.cs)
                {
                    ct.Jn = e.Jn;
                    Push2(ct, ct.Normal * ct.Jn);
                }
                break;
            }
        }
    }

    /// <summary>Is body <paramref name="i"/> (-1: the map) a free body the solver held still this tick because it slept (it may have woken in the step since)?</summary>
    private static bool AsleepFree(int i) => i >= 0 && !_dyn[i] && _bodies[i] is { Anchored: false, Pinned: false, Frozen: false, CarriedBy: 0, SpaceShip: 0 };

    private static void WarmStore()
    {
        if (_contactCount == 0)
            return;
        var mask = _warm.Length - 1;
        for (var k = 0; k < _contactCount; k++)
        {
            ref var ct = ref _contacts[k];
            if (ct.Key == 0 || ct.Jn <= 0 && ct.Beam <= 0 || ct.Hit)
                continue; // (a blow isn't a load: starting next tick from it would throw the body back)
            if (ct.NA + ct.NB > 0 && (AsleepFree(ct.A) || AsleepFree(ct.B)))
                continue; // (a joint pushing on a body asleep at this tick's start: solved as a wall, its push runs to the motor's strength; the body wakes next tick, and starting from that push threw a 22 kg crate off a lift platform as it set off, 2026-11-29)
            var slot = (int)ct.Key & mask;
            // (the first free or old slot of the four; an old contact's place is taken)
            for (var probe = 0; probe < 4; probe++)
            {
                var at = (int)(ct.Key + (ulong)probe) & mask;
                if (_warm[at].Key == ct.Key || _warm[at].Tick != _warmTick)
                {
                    slot = at;
                    break;
                }
            }
            ref var e = ref _warm[slot];
            e.Key = ct.Key;
            e.Tick = _warmTick;
            e.Jn = ct.Jn;
        }
    }

    /// <summary>How a group moves this tick: the velocity at <paramref name="at"/> and the spin (the speed its motors may reach counts, so a stalled arm still looks ahead).</summary>
    private static void GroupMotion(Construct c, int index, int seg, Vector3 at, out Vector3 v, out Vector3 w, bool posedMoves = false)
    {
        v = Vector3.Zero;
        w = Vector3.Zero;
        if (_dyn[index] || posedMoves && (c.SpaceShip != 0 || c.CarriedBy != 0 || c.Frame != 0))
        {
            // (between bodies, a ship out of the bubble is posed by its flight, not stepped, but it moves: as the solver's VelSide, so a loose
            // piece aboard it at orbital speed is still beside it, not 3 m a tick away; the ground pass keeps a posed ship still)
            v = c.Vel + Vector3.Cross(c.AngVel, at - c.WorldCom);
            w = c.AngVel;
        }
        if (!_jact[index])
            return;
        for (var guard = 0; seg > 0 && seg <= c.JointCount && guard <= Construct.MaxJoints; guard++)
        {
            var at2 = seg - 1;
            ref var j = ref c.Joints[at2];
            seg = j.ParentSeg;
            if (j.Freeform)
                continue;
            var slot = _jBase[index] + at2;
            var jv = _jMotorMax[slot] > 0 && MathF.Abs(_jWant[slot]) > MathF.Abs(j.Vel) ? _jWant[slot] : j.Vel;
            if (j.Slides)
                v += _jAxis[slot] * jv;
            else
            {
                v += Vector3.Cross(_jAxis[slot], at - _jPivot[slot]) * jv;
                w += _jAxis[slot] * jv;
            }
        }
    }

    /// <summary>The narrow test of two world pieces (hulls through their shapes), appending to the candidates.</summary>
    private static int Narrow(in WBox a, ConstructCollider ca, in CFrame fa, in WBox b, ConstructCollider? cb, in CFrame fb, float margin, int n)
    {
        if (a.Hull < 0 && b.Hull < 0)
            return ConstructNarrow.BoxBox(a, b, margin, _cand, n);
        if (!ConstructNarrow.Overlapping(a, b, -margin))
            return n; // (a hull sits inside its leaf's box: boxes further apart than the margin give no point, and moving each hull into the world costs 2-3 us; 2026-11-22)
        if (a.Hull >= 0)
            _sa.FromHull(ca.Hulls[a.Hull], fa);
        else
            _sa.FromBox(a);
        if (b.Hull >= 0)
            _sb.FromHull(cb!.Hulls[b.Hull], fb);
        else
            _sb.FromBox(b);
        return ConstructNarrow.HullHull(_sa, _sb, margin, _cand, n);
    }

    private static float Thin(in WBox b) => MathF.Min(b.H.X, MathF.Min(b.H.Y, b.H.Z));

    /// <summary>
    /// Two pieces, swept when one could pass the other within this tick: tried along the way (a few steps, only for a fast
    /// thin piece that the test where it stands found nothing for). What it finds is moved back to now, with the gap it closes
    /// on the way, so the solve lets it come that far and no further. <paramref name="rel"/>: a's velocity against b's,
    /// <paramref name="spin"/>: a's spin against b's.
    /// </summary>
    private static int Swept(in WBox a, ConstructCollider ca, in CFrame fa, in WBox b, ConstructCollider? cb, in CFrame fb, Vector3 rel, Vector3 spin, float margin, float dt, int n)
    {
        var got = Narrow(a, ca, fa, b, cb, fb, margin, n);
        if (got > n)
            return got;
        var travel = rel.Length() * dt + spin.Length() * dt * a.H.Length();
        var thin = 2 * (Thin(a) + Thin(b));
        if (travel < 0.5f * thin || travel < 0.02f)
            return n;
        var steps = Math.Clamp((int)MathF.Ceiling(travel / MathF.Max(thin, 0.05f)), 1, 6);
        for (var s = 1; s <= steps; s++)
        {
            var f = dt * s / steps;
            var m = a;
            m.Hull = -1; // (a hull goes along as its box)
            var turn = spin * f;
            m.C += rel * f;
            if (turn != Vector3.Zero)
            {
                m.X = Vector3.Normalize(m.X + Vector3.Cross(turn, m.X));
                m.Y = Vector3.Normalize(m.Y + Vector3.Cross(turn, m.Y));
                m.Z = Vector3.Normalize(m.Z + Vector3.Cross(turn, m.Z));
            }
            var o = b;
            o.Hull = -1;
            got = ConstructNarrow.BoxBox(m, o, Skin, _cand, n);
            if (got == n)
                continue;
            var kept = n;
            for (var k = n; k < got; k++)
            {
                ref var p = ref _cand[k];
                var close = Vector3.Dot(rel, p.N);
                if (close >= 0)
                    continue; // (it moves away along this normal: nothing to stop)
                var q = p;
                q.P -= rel * f;
                q.Gap = MathF.Max(0, p.Gap) - close * f;
                _cand[kept++] = q;
            }
            return kept;
        }
        return n;
    }

    /// <summary>
    /// Every how many pieces a walk takes so that <paramref name="found"/> of them share what is left of the candidate points
    /// from <paramref name="n"/>: a capital hull flat on a floor keeps points all over it, not only its first thousand pieces.
    /// </summary>
    private static int Spread(int found, int n) => Math.Max(1, found / Math.Max(1, (MaxCand - 16 - n) / ConstructNarrow.MaxPoints));

    /// <summary>Does <paramref name="wheels"/>'s wheel stand on <paramref name="other"/>, on its ray, as on the map (<see cref="DeckMassShare"/>)?</summary>
    private static bool WheelGround(Construct wheels, Construct other) => other.Anchored || other.Mass >= wheels.Mass * DeckMassShare;

    /// <summary>A sprung landing foot's give against a deck (a body its rays stand on: <see cref="WheelGround"/>), the pad flat on it; else 0.</summary>
    private static float PairFootGive(Construct a, int partA, Construct b, int partB, Vector3 n)
    {
        if (a.GearFootCount > 0 && WheelGround(a, b) && MathF.Abs(Vector3.Dot(n, Vector3.Transform(Vector3.UnitY, a.Rot))) > 0.7f && ConstructDoors.FootGive(a, partA) is var ga and > 0)
            return ga;
        if (b.GearFootCount > 0 && WheelGround(b, a) && MathF.Abs(Vector3.Dot(n, Vector3.Transform(Vector3.UnitY, b.Rot))) > 0.7f && ConstructDoors.FootGive(b, partB) is var gb and > 0)
            return gb;
        return 0;
    }

    /// <summary>
    /// Group <paramref name="g"/>'s move this step (<paramref name="move"/>, world axes, at most <see cref="MaxSweep"/>) and the
    /// metres its spin (and up to <see cref="AllRound"/> of its move) may carry a piece any way, with the skin (<paramref name="round"/>): what it can reach of the world is its box
    /// swept along the one and grown by the other (<see cref="WorldCompound"/>, <see cref="ShapesAgainst"/>).
    /// </summary>
    /// <summary>Metres of a group's move it reaches every way, not only ahead (<see cref="Sweep"/>): up to a tick at 60 m/s nothing changes.</summary>
    private const float AllRound = 1f;

    private static void Sweep(in CFrame f, ConstructCollider col, int g, Vector3 v, Vector3 w, float dt, out Vector3 move, out float round)
    {
        move = v * dt;
        var len = move.Length();
        if (len > MaxSweep)
            move *= MaxSweep / len;
        else if (!float.IsFinite(len))
            move = Vector3.Zero;
        round = Skin + MathF.Min(AllRound, move.Length()) + MathF.Min(MaxSweep, w.Length() * dt * col.Nodes[col.Groups[g].Root].Half.Length()); // (a slow body still reaches its whole travel every way, as before: the solve may turn it back onto what is behind it)
    }

    /// <summary>The map and the ground against every piece of a moving construct.</summary>
    private static void WorldCompound(Construct c, short index, IWorldQuery query, float dt)
    {
        var col = c.Collider;
        var n = 0;
        for (var g = 0; g < col.GroupCount; g++)
        {
            int seg = col.Groups[g].Seg;
            if (!(_dyn[index] || _jact[index] && seg != 0))
                continue; // (an anchored base: only what its joints swing)
            c.WorldFrame(seg, out var q, out var t);
            var f = CFrame.Of(q, t);
            ref var root = ref col.Nodes[col.Groups[g].Root];
            var mid = f.Point(root.Centre);
            GroupMotion(c, index, seg, mid, out var v, out var w);
            var travel = MathF.Min(MaxSweep, (v.Length() + w.Length() * root.Half.Length()) * dt); // (MaxSweep: a body flung absurdly fast tunnels, it never gathers a planet's worth)
            var margin = Skin + travel;
            // What the group can reach this step: its box swept along its own move, with the spin's share all round. Not its travel
            // every way: at 600 m/s that was a 10 m shell round the New Horizon skimming the yard, every piece against every ground
            // triangle under it, 30-60 ms a step (2026-11-29, --tunnel-check).
            Sweep(f, col, g, v, w, dt, out var move, out var round);
            var ext = CFrame.Abs(f, root.Half) + new Vector3(round);
            var lo = mid - ext + Vector3.Min(move, Vector3.Zero);
            var hi = mid + ext + Vector3.Max(move, Vector3.Zero);
            var start = n;
            query.Gather(lo, hi, ShapesFilter, _gather);
            n = ShapesAgainst(c, col, g, f, mid, v, w, query, margin, dt, n);
            if (query.Terrain is { } terrain)
            {
                var size = hi - lo;
                var cell = terrain.Data.Cell;
                if (size.X * size.Z <= BigFootprintCells * cell * cell)
                {
                    query.Gather(lo, hi, GroundFilter, _gather);
                    n = ShapesAgainst(c, col, g, f, mid, v, w, query, margin, dt, n);
                }
                else
                    n = GroundLeafByLeaf(c, col, g, f, mid, v, w, query, margin, dt, n);
            }
            else if (query is PhysicsWorld { Planet: { } planet } && planet.RoughAltitude((lo + hi) * 0.5f) <= ((hi - lo) * 0.5f).Length() + 2f)
                n = PlanetGround(c, col, g, f, mid, v, w, query, planet, lo, hi, margin, dt, n); // (a planetoid's ground: Source/Planets)
            if (query is PhysicsWorld { Planet.Flora: { } flora })
            {
                // A planet's trees are solid only to constructs (Sean, 2026-11-22: people walk through them): PlanetFlora.cs.
                _gather.Clear();
                var rough = flora.Planet.RoughAltitude((lo + hi) * 0.5f);
                flora.GatherTrunks(lo, hi, _gather, FloraClear, rough);
                flora.GatherRocks(lo, hi, _gather, rough); // (and its monoliths, solid to everything: the filters above leave them out with the trunks)
                if (_gather.Count > 0)
                {
                    var nb = n;
                    n = ShapesAgainst(c, col, g, f, mid, v, w, query, margin, dt, n);
                    n = Fell(c, nb, n); // (a heavy body driving into a trunk fells it: ConstructFelling.cs)
                }
            }
            n = start + ReducePoints(_cand.AsSpan(start, n - start));
        }
        for (var k = 0; k < n; k++)
        {
            ref var p = ref _cand[k];
            ref var leaf = ref col.Leaves[p.LeafA];
            if (_contactCount >= MaxContacts - 1)
                return;
            var u0 = _chainCount;
            var un = _jact[index] && leaf.Seg != 0 && leaf.WheelIx < 0 ? Chain(c, index, leaf.Seg, p.P, out _) : 0; // (a wheel's knock goes to the body, not through the steering)
            if (un < 0)
                return;
            WheelContact(c, leaf, out var tyre, out var bounce);
            var gap = p.Gap;
            if (c.GearFootCount > 0 && ConstructDoors.FootGive(c, leaf.Part) is var give and > 0 && Vector3.Dot(p.N, Vector3.Transform(Vector3.UnitY, c.Rot)) > 0.7f)
                gap += give; // (a sprung landing foot: its spring has the ground first, its pad is the bump stop: ConstructPhysicsGear.cs)
            if (Add(index, -1, p.P, p.N, gap, leaf.WheelIx >= 0 ? RollFriction * tyre : WorldFriction, u0, un))
            {
                _chainCount += un;
                ref var ct = ref _contacts[_contactCount - 1];
                ct.Key = WarmKey(c.Id, -1, leaf.Seg, c.ToLocal(p.P));
                ct.Bounce = bounce;
            }
        }
        if (c.ScoopCount > 0 || c.CutterCount > 0)
            ScoopRows(c, index, dt);
    }

    /// <summary>
    /// What the ground does to a scoop with its edge in it (ConstructScoops.cs): one row at the edge, in place of its boxes' contacts,
    /// holding with at most the force the ground stands (<see cref="Contact.Cap"/>), so a parked scoop rests on it and a harder push
    /// goes in. Its friction has a limit of its own, so the ground drags on a scoop drawn through it.
    /// </summary>
    private static void ScoopRows(Construct c, short index, float dt)
    {
        for (var k = 0; k < c.ScoopCount; k++)
        {
            ref var s = ref c.Scoops![k];
            if (!s.Engaged || s.Cap <= 0)
                continue;
            int seg = c.Parts[s.Part].Seg;
            if (!(_dyn[index] || _jact[index] && c.MoveSeg(seg) != 0))
                continue;
            var u0 = _chainCount;
            var un = _jact[index] && seg != 0 ? Chain(c, index, seg, s.Row, out _) : 0;
            if (un < 0)
                return;
            if (Add(index, -1, s.Row, s.Up, 0, 1f, u0, un))
            {
                _chainCount += un;
                _contacts[_contactCount - 1].Cap = s.Cap * dt;
                _contacts[_contactCount - 1].Drag = s.Drag * dt;
            }
            if (!float.IsNaN(s.HeelGap)) // (a drag scoop's heel: the ground under the back of its floor, as its boxes' contacts would be)
            {
                u0 = _chainCount;
                un = _jact[index] && seg != 0 ? Chain(c, index, seg, s.Heel, out _) : 0;
                if (un >= 0 && Add(index, -1, s.Heel, GravityFrames.UpAt(s.Heel), s.HeelGap, WorldFriction, u0, un))
                    _chainCount += un;
            }
        }
        for (var k = 0; k < c.CutterCount; k++) // (a trencher's chain in the ground: one row as a scoop's, ConstructCutters.cs)
        {
            ref var s = ref c.Cutters![k];
            if (!s.Engaged || s.Cap <= 0)
                continue;
            int seg = c.Parts[s.Part].Seg;
            if (!(_dyn[index] || _jact[index] && c.MoveSeg(seg) != 0))
                continue;
            var u0 = _chainCount;
            var un = _jact[index] && seg != 0 ? Chain(c, index, seg, s.Row, out _) : 0;
            if (un < 0)
                return;
            if (Add(index, -1, s.Row, s.Up, 0, 1f, u0, un))
            {
                _chainCount += un;
                _contacts[_contactCount - 1].Cap = s.Cap * dt;
                _contacts[_contactCount - 1].Drag = s.Drag * dt;
            }
        }
    }

    /// <summary>
    /// A big construct over fine ground: its pieces that can reach the ground, each against its own patch of it, so the cells
    /// under the whole of it are never walked. Bounded whatever the body's size (a capital hull lying in the heather, a fitted
    /// Titan's thousands of pieces): only the <see cref="MaxGroundLeaves"/> lowest pieces (<see cref="PickGroundLeaves"/>) are
    /// asked, and they share <see cref="MaxGroundTris"/> triangles, spread over each one's patch.
    /// </summary>
    private static int GroundLeafByLeaf(Construct c, ConstructCollider col, int g, in CFrame f, Vector3 mid, Vector3 v, Vector3 w, IWorldQuery query, float margin, float dt, int n)
    {
        PickGroundLeaves(col, g, f, margin, query.Terrain!.Data, null);
        return GroundPicked(c, col, g, f, mid, v, w, query, margin, dt, n);
    }

    /// <summary>Pieces of one group asked about the ground in one tick, at most (<see cref="GroundLeafByLeaf"/>, <see cref="PlanetGround"/>).</summary>
    private const int MaxGroundLeaves = 32;

    /// <summary>Ground triangles those pieces are tested against in one tick, shared out between them.</summary>
    private const int MaxGroundTris = 512;

    /// <summary>Pieces this close to each other's height over the ground count as level: among them the kept ones are spread.</summary>
    private const float GroundTie = 0.25f;

    private static readonly int[] _pickLeaf = new int[MaxGroundLeaves];
    private static readonly float[] _pickScore = new float[MaxGroundLeaves];
    private static int _picked;

    /// <summary>
    /// The pieces of group <paramref name="g"/> nearest the ground, lowest first, at most <see cref="MaxGroundLeaves"/> of them,
    /// for a fixed number of ground queries a tick whatever the body's size: the ones it found last tick, looked at again, and
    /// the next <see cref="GroundSlice"/> of the rest in turn (<see cref="GroundFirstLook"/> at the first look after the
    /// collider is built). A big body turns slowly, so a piece coming down to the ground is in the slice within a few tenths
    /// of a second; a fitted Titan built again settles a centimetre or two before its first looks have been round it.
    /// One of <paramref name="terrain"/> (a height map) or <paramref name="planet"/>.
    /// </summary>
    private static void PickGroundLeaves(ConstructCollider col, int g, in CFrame f, float margin, TerrainData? terrain, Planetoid? planet)
    {
        if (col.GroundPicked.Length < col.GroupCount)
        {
            // (a body's first big group on the ground: its memory, once)
            col.GroundPicks = new int[col.GroupCount * MaxGroundLeaves];
            col.GroundPicked = new int[col.GroupCount];
            col.GroundCursor = new int[col.GroupCount];
            Array.Fill(col.GroundPicked, -1);
        }
        ref var gr = ref col.Groups[g];
        var mine = col.GroundPicks.AsSpan(g * MaxGroundLeaves, MaxGroundLeaves);
        var had = col.GroundPicked[g];
        _picked = 0;
        // Last tick's lowest, as they are now...
        for (var i = 0; i < had; i++)
        {
            var k = mine[i];
            if (k >= gr.First && k < gr.First + gr.Count)
                ScoreGroundLeaf(col, k, f, margin, terrain, planet);
        }
        // ...and the next slice of the rest (a bigger one at the first look).
        var count = Math.Min(gr.Count, had < 0 ? GroundFirstLook : GroundSlice);
        var at = col.GroundCursor[g];
        for (var n = 0; n < count; n++)
        {
            if (at >= gr.Count)
                at = 0;
            var k = gr.First + at++;
            if (had > 0 && mine[..had].Contains(k))
                continue;
            ScoreGroundLeaf(col, k, f, margin, terrain, planet);
        }
        col.GroundCursor[g] = at;
        for (var i = 0; i < _picked; i++)
            mine[i] = _pickLeaf[i];
        col.GroundPicked[g] = _picked;
    }

    /// <summary>Pieces of a big group looked at afresh each tick, besides those it last found lowest (<see cref="PickGroundLeaves"/>).</summary>
    private const int GroundSlice = 256;

    /// <summary>Pieces looked at in a group's first tick on the ground after its collider is built (no lowest kept yet).</summary>
    private const int GroundFirstLook = 2048;

    /// <summary>
    /// Scores one piece for <see cref="PickGroundLeaves"/>: how far its lowest point is over the ground under its centre, less
    /// its width (a long slab over a slope reaches down at its far end), with a little of a hash of its index so that among
    /// pieces level with each other (within <see cref="GroundTie"/>) the ones kept are spread over the underside, not the first
    /// found. Pieces the ground can't reach, or deep under it, are passed over.
    /// </summary>
    private static void ScoreGroundLeaf(ConstructCollider col, int k, in CFrame f, float margin, TerrainData? terrain, Planetoid? planet)
    {
        ref var lf = ref col.Leaves[k];
        if (lf.Wheel || lf.Dead || lf.NoGround)
            return;
        col.World(k, f, out var box);
        Vector3 up;
        float over;
        if (terrain != null)
        {
            if (box.C.Y - box.H.Length() > terrain.HighestGround + 1)
                return;
            up = Vector3.UnitY;
            over = box.C.Y - terrain.GroundBelow(box.C.X, box.C.Z, box.C.Y + box.H.Length());
        }
        else
        {
            up = Vector3.Normalize(box.C - planet!.Center);
            over = planet.Altitude(box.C);
        }
        var down = MathF.Abs(Vector3.Dot(box.X, up)) * box.H.X + MathF.Abs(Vector3.Dot(box.Y, up)) * box.H.Y + MathF.Abs(Vector3.Dot(box.Z, up)) * box.H.Z;
        var wide = MathF.Sqrt(MathF.Max(0, box.H.LengthSquared() - down * down));
        var clear = over - down; // (its lowest point over the ground under its centre)
        if (clear > margin + 1 + 2 * wide || over + down < -(margin + 1 + MaxGroundDepth + 2 * wide))
            return; // (the ground can't rise to it within its width; or it is deep under the ground, past where a sheet of it holds anything)
        var spread = (uint)k * 2654435761u >> 8; // (Knuth's multiplicative hash: neighbours far apart in it)
        PickLeaf(k, clear - wide + GroundTie * (spread / (float)(1 << 24)));
    }

    /// <summary>Keeps the <see cref="MaxGroundLeaves"/> lowest-scoring leaves, in score order (ties: the first found).</summary>
    private static void PickLeaf(int k, float score)
    {
        var at = _picked;
        if (at == MaxGroundLeaves)
        {
            if (score >= _pickScore[at - 1])
                return;
            at--;
        }
        else
            _picked++;
        while (at > 0 && _pickScore[at - 1] > score)
        {
            _pickLeaf[at] = _pickLeaf[at - 1];
            _pickScore[at] = _pickScore[at - 1];
            at--;
        }
        _pickLeaf[at] = k;
        _pickScore[at] = score;
    }

    /// <summary>The picked leaves (<see cref="PickGroundLeaves"/>) against their own patches of ground, sharing <see cref="MaxGroundTris"/> triangles.</summary>
    private static int GroundPicked(Construct c, ConstructCollider col, int g, in CFrame f, Vector3 mid, Vector3 v, Vector3 w, IWorldQuery query, float margin, float dt, int n)
    {
        if (_picked == 0)
            return n;
        var cap = MaxGroundTris / _picked;
        for (var i = 0; i < _picked && n < MaxCand - 64; i++)
        {
            var k = _pickLeaf[i];
            col.World(k, f, out var box);
            var e = CFrame.Abs(new CFrame { X = box.X, Y = box.Y, Z = box.Z }, box.H) + new Vector3(margin);
            query.Gather(box.C - e, box.C + e, GroundFilter, _gather);
            if (_gather.Count == 0)
                continue;
            ThinShapes(_gather, cap);
            n = ShapesAgainst(c, col, g, f, mid, v, w, query, margin, dt, n, k);
        }
        return n;
    }

    /// <summary>At most <paramref name="cap"/> of the shapes, spread evenly through the list (a big slab's patch of ground: every few cells).</summary>
    private static void ThinShapes(List<ContactShape> list, int cap)
    {
        var count = list.Count;
        if (count <= cap)
            return;
        var span = CollectionsMarshal.AsSpan(list);
        var step = (count + cap - 1) / cap;
        var kept = 0;
        for (var i = 0; i < count; i += step)
            span[kept++] = span[i];
        list.RemoveRange(kept, count - kept);
    }

    /// <summary>
    /// A planetoid's ground under group <paramref name="g"/> (docs/planets/PLANETS.md, "Collision"): its triangles round the
    /// whole group, or for a big group each leaf's own patch, as <see cref="GroundLeafByLeaf"/> does on a flat map.
    /// </summary>
    private static int PlanetGround(Construct c, ConstructCollider col, int g, in CFrame f, Vector3 mid, Vector3 v, Vector3 w, IWorldQuery query, Planetoid planet, Vector3 lo, Vector3 hi, float margin, float dt, int n)
    {
        var size = hi - lo;
        var cell = (float)planet.Cell;
        // (the footprint on the ground: the two largest sides of the box round the group, whichever way "up" points)
        var foot = size.X * size.Y * size.Z / MathF.Max(MathF.Min(size.X, MathF.Min(size.Y, size.Z)), 1e-3f);
        if (foot <= BigFootprintCells * cell * cell)
        {
            query.Gather(lo, hi, GroundFilter, _gather); // (PhysicsWorld.Gather: the planet's triangles)
            return ShapesAgainst(c, col, g, f, mid, v, w, query, margin, dt, n);
        }
        PickGroundLeaves(col, g, f, margin, null, planet);
        return GroundPicked(c, col, g, f, mid, v, w, query, margin, dt, n);
    }

    /// <summary>The shapes gathered against group <paramref name="g"/>'s pieces (or the one leaf <paramref name="only"/>).</summary>
    private static int ShapesAgainst(Construct c, ConstructCollider col, int g, in CFrame f, Vector3 mid, Vector3 v, Vector3 w, IWorldQuery query, float margin, float dt, int n, int only = -1)
    {
        var shapes = CollectionsMarshal.AsSpan(_gather);
        var leaves = _leafBuf.AsSpan();
        var noFrame = default(CFrame);
        // (the pieces that can reach a shape: those in its box swept back along the group's move, in the group's frame, with the spin's share round it)
        Sweep(f, col, g, v, w, dt, out var move, out var round);
        var back = f.LocalDir(move);
        Vector3 backLo = Vector3.Min(back, Vector3.Zero), backHi = Vector3.Max(back, Vector3.Zero);
        for (var si = 0; si < shapes.Length; si++)
        {
            ref readonly var s = ref shapes[si];
            int found;
            if (only >= 0)
            {
                leaves[0] = only;
                found = 1;
            }
            else if (s.Type == ContactShape.TypeBox)
            {
                var o = new CFrame { X = f.LocalDir(s.Box.AxisX), Y = f.LocalDir(s.Box.AxisY), Z = f.LocalDir(s.Box.AxisZ) };
                var bc = f.Local(s.Box.Center);
                var bh = CFrame.Abs(o, s.Box.Half);
                found = col.Collect(g, bc - (backLo + backHi) * 0.5f, bh + (backHi - backLo) * 0.5f + new Vector3(round), leaves);
            }
            else
            {
                // (the triangle's bounds in the group's frame)
                Vector3 a = f.Local(s.A), b = f.Local(s.B), e = f.Local(s.C);
                var lo = Vector3.Min(a, Vector3.Min(b, e)) - backHi;
                var hi = Vector3.Max(a, Vector3.Max(b, e)) - backLo;
                found = col.Collect(g, (lo + hi) * 0.5f, (hi - lo) * 0.5f + new Vector3(round), leaves);
            }
            if (found == 0)
                continue;
            if (s.Type == ContactShape.TypeBox)
            {
                var other = new WBox { C = s.Box.Center, X = s.Box.AxisX, Y = s.Box.AxisY, Z = s.Box.AxisZ, H = s.Box.Half, Hull = -1 };
                var every = Spread(found, n);
                for (var i = 0; i < found && n < MaxCand - 16; i += every)
                {
                    var k = leaves[i];
                    if (col.Leaves[k].Wheel)
                    {
                        if (col.Leaves[k].WheelIx >= 0)
                            n = WheelBoxShape(c, k, col, f, other, margin, n);
                        continue; // (a wheel stays out as its boxes: its cylinder meets what it meets)
                    }
                    col.World(k, f, out var box);
                    var from = n;
                    n = Swept(box, col, f, other, null, noFrame, v + Vector3.Cross(w, box.C - mid), w, margin, dt, n);
                    for (; from < n; from++)
                        _cand[from].LeafA = k;
                }
                continue;
            }
            var nt = Vector3.Cross(s.B - s.A, s.C - s.A);
            var len = nt.LengthSquared();
            if (len < 1e-12f)
                continue;
            nt /= MathF.Sqrt(len);
            var step = Spread(found, n);
            for (var i = 0; i < found && n < MaxCand - 16; i += step)
            {
                var k = leaves[i];
                ref var lf = ref col.Leaves[k];
                if (lf.Wheel && (lf.WheelIx < 0 || !WheelLive(c, lf)))
                    continue;
                if (lf.Scoop && s.Id.Kind == ShapeKind.Terrain && c.ScoopEngaged(lf.Part))
                    continue; // (its edge is in the ground: ScoopRows stands for it)
                if (lf.NoGround && s.Id.Kind == ShapeKind.Terrain)
                    continue; // (a flush pod's housing under a deck on the ground: Leaf.NoGround)
                WBox box;
                CFrame hub = default;
                if (lf.WheelIx >= 0)
                {
                    ref var wh = ref c.Wheels[lf.WheelIx];
                    var under = nt;
                    if (only < 0 && s.OneSided && Rides(c, ref wh, ref under, float.MaxValue, true))
                        continue; // (the ground it stands on: the rays have that)
                    WheelBox(c, lf.WheelIx, f, out hub, out box);
                    _sa.FromWheel(hub, wh.Radius, wh.HalfWidth);
                }
                else
                {
                    col.World(k, f, out box);
                    if (box.Hull >= 0)
                        _sa.FromHull(col.Hulls[box.Hull], f);
                    else
                        _sa.FromBox(box);
                }
                var side = nt;
                var deepest = MaxGroundDepth;
                if (!s.OneSided)
                {
                    // A sheet with two sides (a dug wall, an open mesh): the side the piece is on.
                    if (Vector3.Dot(nt, box.C - s.A) < 0)
                        side = -nt;
                    deepest = 0.25f + Thin(box);
                }
                var from = n;
                n = ConstructNarrow.PieceTriangle(_sa, s.A, s.B, s.C, side, margin, deepest, _cand, n);
                var kept = from;
                for (var j = from; j < n; j++)
                {
                    ref var p = ref _cand[j];
                    // (behind a steep neighbour's sheet but above the ground: no contact)
                    if (lf.WheelIx >= 0 && Rides(c, ref c.Wheels[lf.WheelIx], ref p.N, p.Gap, true))
                        continue;
                    if (p.Gap < -0.03f && s.Id.Kind == ShapeKind.Terrain && (query.Terrain is { } tr ? tr.GroundBelow(p.P.X, p.P.Z, p.P.Y) <= p.P.Y : query is PhysicsWorld { Planet: { } pl } && pl.Altitude(p.P) >= 0))
                        continue;
                    p.LeafA = k;
                    if (kept != j)
                        _cand[kept] = p;
                    kept++;
                }
                n = kept;
                if (kept > from && lf.Scoop && s.Id.Kind == ShapeKind.Terrain && c.CutterCount > 0)
                    for (var j = from; j < kept; j++)
                        if (_cand[j].Gap < 0.01f) // (met, not only near: a speculative point a few cm off is no touch)
                        {
                            ConstructCutters.Touch(c, lf.Part); // (a turning drum against a face: next step it bites, ConstructCutters.Drum)
                            break;
                        }
            }
        }
        return n;
    }

    /// <summary>
    /// The points of one rigid group against one thing, thinned: per normal, the deepest and the furthest out round it (a
    /// flat hull needs its corners, not every part's), the nearer surface first where pieces lie in layers (<see cref="NearFirst"/>). Returns how many stay, at the start of <paramref name="p"/>.
    /// </summary>
    private static int ReducePoints(Span<CPoint> p)
    {
        var n = p.Length;
        if (n <= KeepPerNormal)
            return n;
        Span<Vector3> normals = stackalloc Vector3[16];
        Span<int> sizes = stackalloc int[16];
        var clusters = 0;
        for (var k = 0; k < n; k++)
        {
            var c = -1;
            for (var i = 0; i < clusters && c < 0; i++)
                if (Vector3.Dot(normals[i], p[k].N) > ClusterDot)
                    c = i;
            if (c < 0)
            {
                c = clusters < 16 ? clusters++ : 15;
                if (c < 15 || sizes[15] == 0)
                {
                    normals[c] = p[k].N;
                    sizes[c] = 0;
                }
            }
            sizes[c]++;
            _cluster[k] = c;
        }
        var keep = _keepFlag.AsSpan(0, n);
        keep.Clear();
        Span<Vector3> dirs = stackalloc Vector3[8];
        for (var c = 0; c < clusters; c++)
        {
            if (sizes[c] <= KeepPerNormal)
            {
                for (var k = 0; k < n; k++)
                    if (_cluster[k] == c)
                        keep[k] = true;
                continue;
            }
            var nn = normals[c];
            var t1 = Vector3.Normalize(MathF.Abs(nn.X) < 0.9f ? Vector3.Cross(nn, Vector3.UnitX) : Vector3.Cross(nn, Vector3.UnitZ));
            var t2 = Vector3.Cross(nn, t1);
            (dirs[0], dirs[1], dirs[2], dirs[3]) = (t1, -t1, t2, -t2);
            (dirs[4], dirs[5], dirs[6], dirs[7]) = (t1 + t2, t1 - t2, -t1 + t2, -t1 - t2);
            var deep = -1;
            var deepGap = float.MaxValue;
            for (var d = 0; d < 8; d++)
            {
                var best = -1;
                var far = float.MinValue;
                for (var k = 0; k < n; k++)
                {
                    if (_cluster[k] != c)
                        continue;
                    var s = Vector3.Dot(dirs[d], p[k].P) - NearFirst * p[k].Gap;
                    if (s > far)
                        (far, best) = (s, k);
                }
                if (best >= 0)
                    keep[best] = true;
            }
            for (var k = 0; k < n; k++)
                if (_cluster[k] == c && p[k].Gap < deepGap)
                    (deepGap, deep) = (p[k].Gap, k);
            if (deep >= 0)
                keep[deep] = true;
        }
        var m = 0;
        for (var k = 0; k < n; k++)
            if (keep[k])
                p[m++] = p[k];
        return m;
    }

    /// <summary>Every piece of the pair against every piece near it, through the trees of each rigid group of each.</summary>
    private static void PairContacts(Construct a, short ia, Construct b, short ib, float dt)
    {
        var ca = a.Collider;
        var cb = b.Collider;
        var nc = _world?.FirstNoCollide(a, b) ?? -1; // (a pair the no-collide tool set: ConstructNoCollide.cs)
        Span<CFrame> fb = stackalloc CFrame[ca.GroupCount == 1 && cb.GroupCount == 1 ? 1 : Construct.MaxJoints + 1];
        for (var g = 0; g < cb.GroupCount; g++)
        {
            b.WorldFrame(cb.Groups[g].Seg, out var q, out var t);
            fb[g] = CFrame.Of(q, t);
        }
        var n = 0;
        var pairs = _pairBuf.AsSpan();
        for (var ga = 0; ga < ca.GroupCount; ga++)
        {
            int sa = ca.Groups[ga].Seg;
            var movesA = _dyn[ia] || _jact[ia] && sa != 0;
            a.WorldFrame(sa, out var qa, out var ta);
            var fa = CFrame.Of(qa, ta);
            var midA = fa.Point(ca.Nodes[ca.Groups[ga].Root].Centre);
            GroupMotion(a, ia, sa, midA, out var va, out var wa, posedMoves: true);
            var spinA = wa.Length() * ca.Nodes[ca.Groups[ga].Root].Half.Length();
            for (var gb = 0; gb < cb.GroupCount; gb++)
            {
                int sb = cb.Groups[gb].Seg;
                var movesB = _dyn[ib] || _jact[ib] && sb != 0;
                if (!movesA && !movesB && !(b.Asleep && sb != 0))
                    continue;
                if (nc >= 0 && _world!.NoCollideGroups(nc, a, sa, b, sb))
                    continue;
                ref readonly var fgb = ref fb[gb];
                var midB = fgb.Point(cb.Nodes[cb.Groups[gb].Root].Centre);
                GroupMotion(b, ib, sb, midB, out var vb, out var wb, posedMoves: true);
                // How near pieces must be to meet this tick: by how fast the two groups close on each other, not by how fast each moves
                // (two bodies coasting side by side in orbit at 200 m/s are still: summed speeds made a 7 m margin, every piece of a torpedo
                // rack a candidate of the one taken off it, 2-3 frames a second; 2026-11-18).
                var spinB = wb.Length() * cb.Nodes[cb.Groups[gb].Root].Half.Length();
                var margin = Skin + ((va - vb).Length() + spinA + spinB) * dt;
                var ba = new CFrame { X = fa.LocalDir(fgb.X), Y = fa.LocalDir(fgb.Y), Z = fa.LocalDir(fgb.Z), T = fa.Local(fgb.T) };
                var count = ca.Pairs(ga, cb, gb, ba, margin, pairs);
                var start = n;
                var every = Spread(count, n);
                for (var i = 0; i < count && n < MaxCand - 16; i += every)
                {
                    int la = pairs[i * 2], lb = pairs[i * 2 + 1];
                    ref var pa = ref ca.Leaves[la];
                    ref var pb = ref cb.Leaves[lb];
                    if (pa.Stub || pb.Stub)
                        continue; // (a wheel's boxes: its cylinder stands for them)
                    if (nc >= 0 && _world!.NoCollideParts(nc, a, sa, pa.Part, b, sb, pb.Part))
                        continue;
                    if (_exOn && (pa.Part == _exPartI || pb.Part == _exPartJ))
                        continue; // (the hitch's own parts, coupled: they meet there)
                    if (pa.WheelIx >= 0 || pb.WheelIx >= 0)
                    {
                        n = WheelPair(a, ca, la, fa, b, cb, lb, fgb, margin, n);
                        continue;
                    }
                    if (pa.Wheel && (pb.Wheel || !_dyn[ib] || WheelGround(a, b)) || pb.Wheel && (!_dyn[ia] || WheelGround(b, a)))
                        continue; // (a track rolls on its rays: only something loose bumps it)
                    ca.World(la, fa, out var wa2);
                    cb.World(lb, fgb, out var wb2);
                    var rel = va + Vector3.Cross(wa, wa2.C - midA) - vb - Vector3.Cross(wb, wb2.C - midB);
                    var from = n;
                    n = Swept(wa2, ca, fa, wb2, cb, fgb, rel, wa - wb, margin, dt, n);
                    for (var k = from; k < n; k++)
                    {
                        ref var p = ref _cand[k];
                        p.LeafA = la;
                        p.LeafB = lb;
                    }
                }
                n = start + ReducePoints(_cand.AsSpan(start, n - start));
            }
        }
        // (in a moving frame, moving is through the frame: a hull doesn't wake what sleeps on it, nor one crate the next; the
        // frame's own changes of motion wake them, ConstructFrames.Carry)
        var framePair = a.Frame == b.Id || b.Frame == a.Id;
        var same = a.Frame != 0 && a.Frame == b.Frame;
        var moving = !framePair && _dyn[ia] && MovesToWake(a, same);
        var movingB = !framePair && _dyn[ib] && MovesToWake(b, same);
        for (var k = 0; k < n; k++)
        {
            ref var p = ref _cand[k];
            if (NearHitch(p.P) || _contactCount >= MaxContacts - 1)
                continue;
            ref var pa = ref ca.Leaves[p.LeafA];
            ref var pb = ref cb.Leaves[p.LeafB];
            if (p.Gap < Skin)
            {
                // Touching: a moving body wakes what it touches (from the next tick); something pushes a sleeping joint: it answers then.
                if (moving && b.Asleep && (!b.Anchored || pb.Seg != 0))
                    b.Wake();
                if (movingB && a.Asleep && (!a.Anchored || pa.Seg != 0))
                    a.Wake();
            }
            var ua = _chainCount;
            var na = _jact[ia] && pa.Seg != 0 && pa.WheelIx < 0 ? Chain(a, ia, pa.Seg, p.P, out _) : 0; // (a wheel's knock goes to the body, not through the steering)
            if (na < 0)
                return;
            _chainCount += na;
            var ub = _chainCount;
            var nb = _jact[ib] && pb.Seg != 0 && pb.WheelIx < 0 ? Chain(b, ib, pb.Seg, p.P, out _) : 0;
            if (nb < 0)
                nb = 0;
            _chainCount += nb;
            WheelContact(a, pa, out var tyreA, out var bounceA);
            WheelContact(b, pb, out var tyreB, out var bounceB);
            // A free wheel rolls along what can stop it (a wall, another vehicle). Anything else its tread carries.
            var rollA = pa.WheelIx >= 0 && !a.Anchored && WheelGround(a, b);
            var rollB = pb.WheelIx >= 0 && !b.Anchored && WheelGround(b, a);
            var gap = p.Gap;
            if ((a.GearFootCount | b.GearFootCount) > 0)
                gap += PairFootGive(a, pa.Part, b, pb.Part, p.N); // (a sprung landing foot on a deck: its spring has it first)
            if (!Add(ia, ib, p.P, p.N, gap, (rollA || rollB ? RollFriction : BodyFriction) * tyreA * tyreB, ua, na, ub, nb))
                return;
            ref var ct = ref _contacts[_contactCount - 1];
            ct.Key = WarmKey(a.Id, b.Id, pa.Seg, a.ToLocal(p.P));
            ct.Bounce = MathF.Max(bounceA, bounceB);
            if (pb.Wheel && !rollB)
                ct.Surf = TreadVel(b, pb.Part, p.P); // (a turning wheel's tread carries what it touches)
            if (pa.Wheel && !rollA)
                ct.Surf -= TreadVel(a, pa.Part, p.P);
            if (b.BeltCount > 0)
                ct.Surf += BeltVel(b, pb.Part); // (a running conveyor's belt too: ConstructDeck.cs)
            if (a.BeltCount > 0)
                ct.Surf -= BeltVel(a, pa.Part);
        }
    }

    /// <summary>
    /// Two ships out of the bubble: each is posed by its flight, not stepped, so the step never pairs them (GameSpaceCollide.cs
    /// asks here instead). Their pieces' contact points this tick, as the step finds them (speculative by their closing speed,
    /// swept when thin): the deepest gap and its normal (from <paramref name="b"/> into <paramref name="a"/>, the mean of the
    /// points near that deepest) and where it is. Returns how many points; 0: apart.
    /// </summary>
    internal static int ShipContact(ConstructWorld world, Construct a, Construct b, float dt, out Vector3 normal, out float gap, out Vector3 at)
    {
        normal = at = Vector3.Zero;
        gap = float.MaxValue;
        var ca = a.Collider;
        var cb = b.Collider;
        var nc = world.FirstNoCollide(a, b);
        var rel = a.Vel - b.Vel;
        var spin = a.AngVel - b.AngVel;
        var margin = Skin + rel.Length() * dt + spin.Length() * dt * MathF.Min(a.Radius, b.Radius);
        var pairs = _pairBuf.AsSpan();
        var n = 0;
        for (var ga = 0; ga < ca.GroupCount; ga++)
        {
            int sa = ca.Groups[ga].Seg;
            a.WorldFrame(sa, out var qa, out var ta);
            var fa = CFrame.Of(qa, ta);
            for (var gb = 0; gb < cb.GroupCount; gb++)
            {
                int sb = cb.Groups[gb].Seg;
                if (nc >= 0 && world.NoCollideGroups(nc, a, sa, b, sb))
                    continue;
                b.WorldFrame(sb, out var qb, out var tb);
                var fb = CFrame.Of(qb, tb);
                var ba = new CFrame { X = fa.LocalDir(fb.X), Y = fa.LocalDir(fb.Y), Z = fa.LocalDir(fb.Z), T = fa.Local(fb.T) };
                var count = ca.Pairs(ga, cb, gb, ba, margin, pairs);
                var start = n;
                var every = Spread(count, n);
                for (var i = 0; i < count && n < MaxCand - 16; i += every)
                {
                    int la = pairs[i * 2], lb = pairs[i * 2 + 1];
                    ref var pa = ref ca.Leaves[la];
                    ref var pb = ref cb.Leaves[lb];
                    if (pa.WheelIx >= 0 || pb.WheelIx >= 0)
                        continue; // (a cylinder's leaf is the bounds of its travel; the wheel's boxes stand for it here)
                    if (nc >= 0 && world.NoCollideParts(nc, a, sa, pa.Part, b, sb, pb.Part))
                        continue;
                    ca.World(la, fa, out var wa);
                    cb.World(lb, fb, out var wb);
                    n = Swept(wa, ca, fa, wb, cb, fb, rel, spin, margin, dt, n);
                }
                n = start + ReducePoints(_cand.AsSpan(start, n - start));
            }
        }
        for (var k = 0; k < n; k++)
            if (_cand[k].Gap < gap)
            {
                gap = _cand[k].Gap;
                at = _cand[k].P;
            }
        for (var k = 0; k < n; k++)
            if (_cand[k].Gap < gap + 0.05f)
                normal += _cand[k].N;
        normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.Zero;
        return normal == Vector3.Zero ? 0 : n;
    }

    /// <summary>Would the held body's piece, moved, overlap a piece of <paramref name="b"/> it doesn't overlap now? (Only a new overlap refuses a step: pr02.)</summary>
    private static bool NewOverlap(Construct c, Construct b, Vector3 move)
    {
        var ca = c.Collider;
        var cb = b.Collider;
        var nc = _world?.FirstNoCollide(c, b) ?? -1;
        Span<int> pairs = _pairBuf.AsSpan();
        const float In = 0.01f;
        var travel = move.Length();
        for (var ga = 0; ga < ca.GroupCount; ga++)
        {
            c.WorldFrame(ca.Groups[ga].Seg, out var qa, out var ta);
            var fa = CFrame.Of(qa, ta);
            var moved = fa;
            moved.T += move;
            for (var gb = 0; gb < cb.GroupCount; gb++)
            {
                b.WorldFrame(cb.Groups[gb].Seg, out var qb, out var tb);
                var fb = CFrame.Of(qb, tb);
                var ba = new CFrame { X = fa.LocalDir(fb.X), Y = fa.LocalDir(fb.Y), Z = fa.LocalDir(fb.Z), T = fa.Local(fb.T) };
                var count = ca.Pairs(ga, cb, gb, ba, travel, pairs);
                for (var i = 0; i < count; i++)
                {
                    if (ca.Leaves[pairs[i * 2]].WheelIx >= 0 || cb.Leaves[pairs[i * 2 + 1]].WheelIx >= 0)
                        continue; // (a cylinder's leaf is the bounds of its travel; the wheel's boxes stand for it here)
                    if (nc >= 0 && _world!.NoCollideParts(nc, c, ca.Groups[ga].Seg, ca.Leaves[pairs[i * 2]].Part, b, cb.Groups[gb].Seg, cb.Leaves[pairs[i * 2 + 1]].Part))
                        continue;
                    cb.World(pairs[i * 2 + 1], fb, out var wb);
                    ca.World(pairs[i * 2], moved, out var wm);
                    if (!PiecesOverlap(wm, ca, moved, wb, cb, fb, In))
                        continue;
                    ca.World(pairs[i * 2], fa, out var wa);
                    if (!PiecesOverlap(wa, ca, fa, wb, cb, fb, In))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// The Nudge tool's step: would <paramref name="c"/>, going from <paramref name="from"/> to <paramref name="to"/> and turning
    /// by <paramref name="turn"/> (about its origin), come newly into another construct? As the physics gun's: never what it
    /// carries or is coupled to, nor what the same player nudges with it.
    /// </summary>
    internal static bool NudgeHits(ConstructWorld world, Construct c, byte player, Vector3 from, Vector3 to, Quaternion turn)
    {
        var bodies = world.Bodies;
        var com = to + Vector3.Transform(c.WorldCom - from, turn);
        for (var j = 0; j < bodies.Count; j++)
        {
            var b = bodies[j];
            if (b == c || b.NudgeBy == player || b.CarriedBy == c.Id || c.CarriedBy == b.Id || b.PartCount == 0)
                continue;
            var reach = c.Radius + b.Radius + 1f;
            if (Vector3.DistanceSquared(com, b.WorldCom) > reach * reach || world.CouplingCount > 0 && world.Coupled(c.Id, b.Id))
                continue;
            if (b.Dirty)
                b.Rebuild();
            if (NewOverlapAt(c, b, from, to, turn))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A spawn just set down (the parts menu's blueprints, back to back on one spot): does any piece of a body from
    /// <paramref name="from"/> on (the spawn and what came with it: a trailer, cargo) sit inside a body before it?
    /// </summary>
    internal static bool SpawnOverlaps(ConstructWorld world, int from)
    {
        var bodies = world.Bodies;
        for (var n = from; n < bodies.Count; n++)
        {
            var c = bodies[n];
            if (c.PartCount == 0)
                continue;
            if (c.Dirty)
                c.Rebuild();
            for (var j = 0; j < from && j < bodies.Count; j++)
            {
                var b = bodies[j];
                if (b.PartCount == 0)
                    continue;
                var reach = c.Radius + b.Radius;
                if (Vector3.DistanceSquared(c.WorldCom, b.WorldCom) > reach * reach)
                    continue;
                if (b.Dirty)
                    b.Rebuild();
                if (PiecesIn(c, b))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Is a piece of <paramref name="c"/> inside a piece of <paramref name="b"/> as they stand (wheels by their boxes)?</summary>
    private static bool PiecesIn(Construct c, Construct b)
    {
        var ca = c.Collider;
        var cb = b.Collider;
        Span<int> pairs = _pairBuf.AsSpan();
        const float In = 0.01f;
        for (var ga = 0; ga < ca.GroupCount; ga++)
        {
            c.WorldFrame(ca.Groups[ga].Seg, out var qa, out var ta);
            var fa = CFrame.Of(qa, ta);
            for (var gb = 0; gb < cb.GroupCount; gb++)
            {
                b.WorldFrame(cb.Groups[gb].Seg, out var qb, out var tb);
                var fb = CFrame.Of(qb, tb);
                var ba = new CFrame { X = fa.LocalDir(fb.X), Y = fa.LocalDir(fb.Y), Z = fa.LocalDir(fb.Z), T = fa.Local(fb.T) };
                var count = ca.Pairs(ga, cb, gb, ba, 0f, pairs);
                for (var i = 0; i < count; i++)
                {
                    if (ca.Leaves[pairs[i * 2]].WheelIx >= 0 || cb.Leaves[pairs[i * 2 + 1]].WheelIx >= 0)
                        continue; // (a cylinder's leaf is the bounds of its travel; the wheel's boxes stand for it here)
                    ca.World(pairs[i * 2], fa, out var wa);
                    cb.World(pairs[i * 2 + 1], fb, out var wb);
                    if (PiecesOverlap(wa, ca, fa, wb, cb, fb, In))
                        return true;
                }
            }
        }
        return false;
    }

    private static bool NewOverlapAt(Construct c, Construct b, Vector3 from, Vector3 to, Quaternion turn)
    {
        var ca = c.Collider;
        var cb = b.Collider;
        Span<int> pairs = _pairBuf.AsSpan();
        const float In = 0.01f;
        var travel = Vector3.Distance(from, to) + Nudge.Angle(Quaternion.Identity, turn) * c.Radius;
        for (var ga = 0; ga < ca.GroupCount; ga++)
        {
            c.WorldFrame(ca.Groups[ga].Seg, out var qa, out var ta);
            var fa = CFrame.Of(qa, ta);
            var moved = CFrame.Of(Quaternion.Normalize(turn * qa), to + Vector3.Transform(ta - from, turn));
            for (var gb = 0; gb < cb.GroupCount; gb++)
            {
                b.WorldFrame(cb.Groups[gb].Seg, out var qb, out var tb);
                var fb = CFrame.Of(qb, tb);
                var ba = new CFrame { X = fa.LocalDir(fb.X), Y = fa.LocalDir(fb.Y), Z = fa.LocalDir(fb.Z), T = fa.Local(fb.T) };
                var count = ca.Pairs(ga, cb, gb, ba, travel, pairs);
                for (var i = 0; i < count; i++)
                {
                    if (ca.Leaves[pairs[i * 2]].WheelIx >= 0 || cb.Leaves[pairs[i * 2 + 1]].WheelIx >= 0)
                        continue;
                    cb.World(pairs[i * 2 + 1], fb, out var wb);
                    ca.World(pairs[i * 2], moved, out var wm);
                    if (!PiecesOverlap(wm, ca, moved, wb, cb, fb, In))
                        continue;
                    ca.World(pairs[i * 2], fa, out var wa);
                    if (!PiecesOverlap(wa, ca, fa, wb, cb, fb, In))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// The same against the map: a solid box newly in the ground or a wall blocks, one that is in it already (a wheel on the
    /// ground) doesn't. At most <see cref="Nudge.BoxesPerTick"/> boxes a tick, in turn (<paramref name="cursor"/>), so a big body stays within a tick's work.
    /// </summary>
    internal static bool NudgeHitsMap(IWorldQuery q, Construct c, Vector3 from, Vector3 to, Quaternion turn, ref int cursor)
    {
        var total = 0;
        for (var i = 0; i < c.PartCount; i++)
            total += c.PartCount > 1 ? ConstructBuild.PlaceSolids(c.DefOf(i)) : c.DefOf(i).SolidBoxes; // (a flush pod's housing doesn't meet the ground: Leaf.NoGround)
        if (total == 0)
            return false;
        var start = cursor % total;
        var left = Math.Min(Nudge.BoxesPerTick, total);
        cursor = (start + left) % total;
        var at = 0;
        for (var i = 0; i < c.PartCount && left > 0; i++)
        {
            var d = c.DefOf(i);
            var boxes = c.PartCount > 1 ? ConstructBuild.PlaceSolids(d) : d.SolidBoxes;
            var first = start > at ? Math.Min(boxes, start - at) : 0; // (those before the cursor wait their turn)
            at += boxes;
            if (first >= boxes && start > at - boxes)
                continue;
            c.WorldFrame(c.Parts[i].Seg, out var pq, out var pt);
            var nq = Quaternion.Normalize(turn * pq);
            var nt = to + Vector3.Transform(pt - from, turn);
            for (var b = first; b < boxes && left > 0; b++, left--)
            {
                c.BoxOf(i, b, out var bc, out var bh);
                var half = Vector3.Max(bh - new Vector3(0.012f), new Vector3(0.004f));
                if (q.OverlapBox(new Obb(nt + Vector3.Transform(bc, nq), half, nq), QueryFilter.All) && !q.OverlapBox(new Obb(pt + Vector3.Transform(bc, pq), half, pq), QueryFilter.All))
                    return true;
            }
        }
        return false;
    }

    private static bool PiecesOverlap(in WBox a, ConstructCollider ca, in CFrame fa, in WBox b, ConstructCollider cb, in CFrame fb, float depth)
    {
        if (a.Hull < 0 && b.Hull < 0)
            return ConstructNarrow.Overlapping(a, b, depth);
        return Narrow(a, ca, fa, b, cb, fb, -depth, MaxCand - 8) > MaxCand - 8;
    }

    /// <summary>Wakes the sleeping free bodies touching one of <paramref name="a"/>'s turning wheels (cs03).</summary>
    private static void WakeOnTread(ConstructWorld world, Construct a, int i, int n)
    {
        var others = world.UseGrid ? NearInSim(world, a, n) : null;
        var m = others?.Count ?? n;
        var ca = a.Collider;
        var pairs = _pairBuf.AsSpan();
        for (var oj = 0; oj < m; oj++)
        {
            var j = others != null ? others[oj].SimIndex : oj;
            if (j == i)
                continue;
            var b = _bodies[j];
            if (!b.Asleep || b.Anchored || b.CarriedBy != 0)
                continue;
            var reach = a.Radius + b.Radius;
            if (Vector3.DistanceSquared(a.WorldCom, b.WorldCom) > reach * reach)
                continue;
            var cb = b.Collider;
            for (var ga = 0; ga < ca.GroupCount && b.Asleep; ga++)
            {
                a.WorldFrame(ca.Groups[ga].Seg, out var qa, out var ta);
                var fa = CFrame.Of(qa, ta);
                for (var gb = 0; gb < cb.GroupCount && b.Asleep; gb++)
                {
                    b.WorldFrame(cb.Groups[gb].Seg, out var qb, out var tb);
                    var fb = CFrame.Of(qb, tb);
                    var ba = new CFrame { X = fa.LocalDir(fb.X), Y = fa.LocalDir(fb.Y), Z = fa.LocalDir(fb.Z), T = fa.Local(fb.T) };
                    var count = ca.Pairs(ga, cb, gb, ba, Skin, pairs);
                    for (var k = 0; k < count && b.Asleep; k++)
                    {
                        ref var la = ref ca.Leaves[pairs[k * 2]];
                        if (!la.Wheel && a.BeltCount == 0 || la.Stub)
                            continue;
                        ca.World(pairs[k * 2], fa, out var wa);
                        cb.World(pairs[k * 2 + 1], fb, out var wb);
                        if (ConstructNarrow.Overlapping(wa, wb, -Skin) && (TreadVel(a, la.Part, wb.C) + BeltVel(a, la.Part)).LengthSquared() > 1e-4f)
                            b.Wake();
                    }
                }
            }
        }
    }
}
