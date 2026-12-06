using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>What one way between compartments is made of: always open, a door's leaf (open by how far it is open, open whole once the leaf is gone), or glass (shut while it holds).</summary>
public enum AirWayKind : byte { Open, Door, Glass, Joint } // Joint: a lift platform's deck or a ramp deck, shut while stowed on its joint

/// <summary>One compartment of a design (pressurised rooms, Karl 2026-11-29): a room, the segments of one room, or a passage through an arm.</summary>
public sealed class AirRoomDef
{
    public string Name = "";
    public float Volume; // m3
    public bool Airlock; // an Airlock room, or a small room with a door out and a door in
    public bool NoShell; // a room drawn with no walls (WallThick 0): it holds no air
    public readonly List<int> Rooms = []; // the design's rooms in it (indices into ShipDesign.Rooms)
    public readonly List<(Vector3 Min, Vector3 Max, int Room)> Boxes = []; // where a person is in it (the ship's frame; Room -1: a passage's box)
}

/// <summary>A way air goes between compartment <see cref="A"/> and <see cref="B"/> (-1: out of the ship), <see cref="Area"/> m2 when open.</summary>
public sealed class AirWayDef
{
    public int A, B;
    public AirWayKind Kind;
    public float Area;
    public Vector3 At; // the ship's frame
    public string? Element, Element2; // the leaf (or glass) that shuts it; a second in series (a boarding hatch's lid at the skin, its cover at the floor)
    public bool Side; // Element2 is beside Element, not in series (a pair of sliding door leaves): the way is open by their mean
    public string Name = "";
}

/// <summary>
/// A design's compartments and the ways between them (docs/sandbox/PRESSURE.md), worked out once a process per design hash from the
/// design itself (its rooms, the designer's checks' <see cref="DesignScene.Check.Ways"/>, and the elements the parts are made of), so
/// every peer has the same with nothing on the wire. The game's side is ShipRooms.cs.
/// </summary>
public sealed class AirLayout
{
    public ShipDesign D = null!;
    public AirRoomDef[] Rooms = [];
    public AirWayDef[] Ways = [];
    /// <summary>The elements whose part is a compartment's wall and floor (a room's shell, a passage's): a hit holes that compartment.</summary>
    public readonly Dictionary<string, int> ShellOf = new(StringComparer.Ordinal);
    /// <summary>Each element that shuts a way: the ways it shuts.</summary>
    public readonly Dictionary<string, List<int>> WaysOf = new(StringComparer.Ordinal);
    /// <summary>A design room's compartment (by the room's index), -1 none.</summary>
    public int[] RoomComp = [];
    /// <summary>Each compartment's leak to the sky through its own meshes (m2), from the leak rays (<see cref="DesignAirLeaks"/>; 0 until done).</summary>
    public float[] Leak = [];
    public volatile bool LeaksDone;
    /// <summary>Each way: false for a pane its room can't see (its wall whole behind it: no way at all), from the leak rays; null until done.</summary>
    public bool[]? GlassSeen;
    public readonly List<string> Notes = [];
    /// <summary>
    /// The design's service network (ShipNetwork.cs): routed from the design the first time something asks (nothing in play does yet), so a
    /// held spawn's air step doesn't carry a whole graph build (two on an overflow) inside the tick's budget. The same on every peer: it
    /// depends only on the design. Null if routing failed: that is logged and the ship carries no network (it is never refused for one).
    /// </summary>
    public ShipNetwork? Network
    {
        get
        {
            if (_netDesign is { } d)
            {
                _netDesign = null;
                _network = RouteSafe(d, _netCheck);
                _netCheck = null;
            }
            return _network;
        }
    }

    private ShipDesign? _netDesign;
    private DesignScene.Check? _netCheck;
    private ShipNetwork? _network;

    /// <summary>The network to route from <paramref name="d"/> when it is first asked for (with the designer's checks the layout had).</summary>
    public void RouteLater(ShipDesign d, DesignScene.Check? check) => (_netDesign, _netCheck, _network) = (d, check, null);

    /// <summary>The network of a design, or null with a log line: a routing fault never takes the ship with it.</summary>
    public static ShipNetwork? RouteSafe(ShipDesign d, DesignScene.Check? check)
    {
        try
        {
            return DesignNetwork.Route(d, check);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException or NullReferenceException or ArithmeticException or KeyNotFoundException)
        {
            Console.WriteLine($"[design] network REFUSED for \"{d.Name}\": {ex.GetType().Name}: {ex.Message} (the ship is built without a service network)");
            return null;
        }
    }

    /// <summary>The compartment holding ship-frame point <paramref name="p"/> (the shell's inside), or -1.</summary>
    public int CompAt(Vector3 p)
    {
        var best = -1;
        for (var k = 0; k < Rooms.Length; k++)
            foreach (var (mn, mx, ri) in Rooms[k].Boxes)
            {
                if (p.X < mn.X || p.Y < mn.Y || p.Z < mn.Z || p.X > mx.X || p.Y > mx.Y || p.Z > mx.Z)
                    continue;
                if (ri >= 0 && !InHullRoom(ri, p))
                    continue;
                best = k;
                if (!Rooms[k].NoShell)
                    return k;
            }
        return best;
    }

    /// <summary>
    /// The compartment holding <paramref name="p"/> (the ship's frame), else the one whose boxes come nearest it (-1: none within NearReach). A crew
    /// station on a part out in the hull (the Gleaner's engines, 4 m aft of its reactor room) is worked from the room beside it, within
    /// <see cref="NearReach"/>.
    /// </summary>
    public const float NearReach = 6f;

    public int CompNear(Vector3 p)
    {
        var k0 = CompAt(p);
        if (k0 >= 0)
            return k0;
        var best = -1;
        var near = NearReach * NearReach; // (further out, an open seat on the hull: the vacuum's)
        for (var k = 0; k < Rooms.Length; k++)
            foreach (var (mn, mx, _) in Rooms[k].Boxes)
            {
                var d = Vector3.DistanceSquared(p, Vector3.Clamp(p, mn, mx));
                if (d < near)
                    (near, best) = (d, k);
            }
        return best;
    }

    /// <summary>A room out to the hull: <paramref name="p"/> within its walls at that height and place along it, not only its outer box
    /// (the shared query, ShipDesigner/DesignAirBounds.cs; asked every tick for everyone aboard, so it allocates nothing).</summary>
    private bool InHullRoom(int ri, Vector3 p) => DesignAirBounds.InHullRoom(HullEdges, ri, p);

    /// <summary>Each room out to the hull's walls, sampled (null: a box room, or a stacked design's).</summary>
    public DesignAirBounds.EdgeTable?[] HullEdges = [];

    /// <summary>Samples the walls of every room out to the hull (when the layout is made).</summary>
    public void Sample() => HullEdges = DesignAirBounds.Sample(D);
}

public static partial class DesignParts
{
    /// <summary>The compartments of the design with hash <paramref name="hash"/>, when it has been made here (null: not, or it has no rooms).</summary>
    public static AirLayout? AirOf(string hash)
    {
        lock (Interned)
            return Makes.TryGetValue(hash, out var m) ? m.Air : null;
    }

    /// <summary>The compartments, the last stage before the colliders are clipped (every element still in the ship's frame).</summary>
    private static IEnumerable<int> AddAir(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        if (d.Rooms.Count == 0)
            yield break;
        var check = st.Check ??= DesignScene.Run(d);
        st.Air = BuildAir(d, check, els);
        yield return els.Count;
    }

    private static AirLayout BuildAir(ShipDesign d, DesignScene.Check check, List<Element> els)
    {
        var L = new AirLayout { D = d };
        var n = d.Rooms.Count;
        // Rooms to compartments: the segments of one room are one (no wall between them): the shared query (DesignAirBounds).
        var rooms = new List<AirRoomDef>();
        L.RoomComp = DesignAirBounds.Compartments(d, out _);
        for (var i = 0; i < n; i++)
        {
            var r = d.Rooms[i];
            var k = L.RoomComp[i];
            if (k == rooms.Count)
                rooms.Add(new AirRoomDef { Name = DesignScene.Name(r) + (d.Decks.Count > 1 ? $" (deck {r.Deck + 1})" : "") });
            var cp = rooms[k];
            cp.Rooms.Add(i);
            var (omn, omx) = DesignAirBounds.OuterBox(d, r);
            cp.Boxes.Add((omn, omx, i));
            cp.Volume += RoomVolume(d, r);
            cp.NoShell |= r.WallThick < 0.005;
            cp.Airlock |= r.Kind == "Airlock room";
        }
        int RoomById(int id) => d.Rooms.FindIndex(r => r.Id == id);
        int CompById(int id) => RoomById(id) is var ri and >= 0 ? L.RoomComp[ri] : -1;
        // Passages through arms: a compartment each, its walls its own elements.
        var passComp = new Dictionary<int, int>();
        foreach (var (k, lay) in check.Passages)
        {
            if (lay == null)
                continue;
            var id = $"pass{k.Id}";
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var e in els)
                if (e.Id == id || e.Id.StartsWith(id + ".", StringComparison.Ordinal))
                    (lo, hi) = (Vector3.Min(lo, e.BoxMin), Vector3.Max(hi, e.BoxMax));
            if (lo.X > hi.X)
                continue;
            var cp = new AirRoomDef { Name = k.Kind == "Lift" ? "Lift passage" : "Walkway", Volume = MathF.Max(1f, (hi - lo).X * (hi - lo).Y * (hi - lo).Z * 0.5f) };
            cp.Boxes.Add((lo, hi, -1));
            passComp[k.Id] = rooms.Count;
            rooms.Add(cp);
        }
        L.Rooms = [.. rooms];
        // The rooms' shells and the passages' walls.
        foreach (var e in els)
        {
            if (e.Kind != "floor")
                continue;
            var at = e.Id.StartsWith("room", StringComparison.Ordinal) ? 4 : e.Id.StartsWith("pass", StringComparison.Ordinal) ? 4 : -1;
            if (at < 0)
                continue;
            var end = at;
            while (end < e.Id.Length && char.IsAsciiDigit(e.Id[end]))
                end++;
            if (end == at || !int.TryParse(e.Id.AsSpan(at, end - at), out var num))
                continue;
            var comp = e.Id[0] == 'r' ? num < n ? L.RoomComp[num] : -1 : passComp.TryGetValue(num, out var pc) ? pc : -1;
            if (comp < 0)
                continue;
            L.ShellOf[e.Id] = comp;
            e.AirShell = true;
        }
        var ways = new List<AirWayDef>();
        var byId = new Dictionary<string, Element>(StringComparer.Ordinal);
        foreach (var e in els)
            byId.TryAdd(e.Id, e);
        void Add(int a, int b, AirWayKind kind, float area, Vector3 at, string? el, string name, string? el2 = null, bool side = false)
        {
            if (a < 0 || a == b || area <= 0)
                return;
            ways.Add(new AirWayDef { A = a, B = b, Kind = kind, Area = area, At = at, Element = el, Element2 = el2, Side = side, Name = name });
        }
        static Vector3 V3(double[] v) => new((float)v[0], (float)v[1], (float)v[2]);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in check.Ways)
        {
            var a = CompById(w.A);
            var at = V3(w.At);
            switch (w.Kind)
            {
                case "door":
                {
                    var b = CompById(w.B);
                    if (b < 0 || a == b)
                        break;
                    var id = w.Door != 0 ? $"door{w.Door}" : AutoDoorId(w.A, w.B);
                    var leaf = byId.ContainsKey(id) ? id : null;
                    var leaf2 = leaf != null && byId.ContainsKey(id + ".1") ? id + ".1" : null; // (a pair of sliding leaves: they move as one)
                    Add(a, b, leaf != null ? AirWayKind.Door : AirWayKind.Open, (float)w.Area, at, leaf, leaf != null ? "door" : "doorway", leaf2, leaf2 != null);
                    if (leaf != null)
                        used.Add(leaf);
                    if (leaf2 != null)
                        used.Add(leaf2);
                    break;
                }
                case "shaft" or "riser":
                    Add(a, CompById(w.B), AirWayKind.Open, (float)w.Area, at, null, w.Kind == "shaft" ? "shaft" : "riser's well");
                    break;
                case "passage":
                    if (passComp.TryGetValue(w.Passage, out var pc))
                    {
                        Add(a, pc, AirWayKind.Open, (float)w.Area, at, null, "walkway's end");
                        Add(CompById(w.B), pc, AirWayKind.Open, (float)w.Area, at, null, "walkway's end");
                    }
                    else
                        Add(a, CompById(w.B), AirWayKind.Open, (float)w.Area, at, null, "walkway");
                    break;
                case "socket" or "glass":
                    SocketWays(L, d, els, w, a, at, (a1, b1, k1, ar, p1, e1, n1, e2) => Add(a1, b1, k1, ar, p1, e1, n1, e2), used, byId);
                    break;
                // "window": a window between rooms has no glass of its own yet (it is cut in the shells): shut for good.
            }
        }
        // Hull windows and rooms' glass (DesignParts.RoomGlass.cs): glass out of whichever compartments they look out of.
        foreach (var e in els)
        {
            if (!e.Glass || used.Contains(e.Id) || !(e.Id.StartsWith("w", StringComparison.Ordinal)))
                continue;
            var mid = (e.BoxMin + e.BoxMax) * 0.5f;
            // A room's glass (DesignParts.RoomGlass.cs) looks out of its own room, whatever height its canopy stands at.
            if (e.Id.StartsWith("wg", StringComparison.Ordinal) && int.TryParse(e.Id.AsSpan(2), out var grid)
                && d.Rooms.FindIndex(r => r.Id == grid) is var gri and >= 0 && Array.FindIndex(L.Rooms, rm => rm.Rooms.Contains(gri)) is var gcp and >= 0)
            {
                Add(gcp, -1, AirWayKind.Glass, MathF.Max(0.1f, e.Area * 0.25f), mid, e.Id, e.Name.ToLowerInvariant());
                continue;
            }
            var comps = NearComps(L, e.BoxMin - new Vector3(0.9f), e.BoxMax + new Vector3(0.9f));
            // Only the rooms it looks out of at their height: half the pane's height within the room's (not the deck under or over it).
            var up = d.Stacked ? 2 : 1;
            var (glo, ghi) = (e.BoxMin[up], e.BoxMax[up]);
            comps.RemoveAll(k => !L.Rooms[k].Boxes.Exists(b => MathF.Min(ghi, b.Max[up]) - MathF.Max(glo, b.Min[up]) >= 0.5f * MathF.Max(0.05f, ghi - glo)));
            if (comps.Count == 0)
            {
                L.Notes.Add($"{e.Name} {e.Id} looks out of no room");
                continue;
            }
            foreach (var cp in comps)
                Add(cp, -1, AirWayKind.Glass, MathF.Max(0.1f, e.Area * 0.25f / comps.Count), mid, e.Id, e.Name.ToLowerInvariant());
        }
        // A room with no walls holds nothing.
        for (var k = 0; k < L.Rooms.Length; k++)
            if (L.Rooms[k].NoShell)
                Add(k, -1, AirWayKind.Open, 20f, (L.Rooms[k].Boxes[0].Min + L.Rooms[k].Boxes[0].Max) * 0.5f, null, "no walls");
        L.Ways = [.. ways];
        for (var i = 0; i < L.Ways.Length; i++)
            foreach (var el in new[] { L.Ways[i].Element, L.Ways[i].Element2 })
                if (el != null)
                {
                    if (!L.WaysOf.TryGetValue(el, out var list))
                        L.WaysOf[el] = list = [];
                    list.Add(i);
                }
        // Airlocks: a small room with a door out and a door in, and nothing always open into the ship (a shaft, a walkway).
        for (var k = 0; k < L.Rooms.Length; k++)
        {
            bool outDoor = false, inDoor = false, open = false;
            foreach (var w in L.Ways)
                if (w.A == k || w.B == k)
                {
                    if (w.Kind == AirWayKind.Door)
                        (outDoor, inDoor) = (outDoor || w.B < 0, inDoor || w.B >= 0);
                    open |= w.Kind == AirWayKind.Open && w.B >= 0;
                }
            if (outDoor && inDoor && !open && L.Rooms[k].Volume <= 30f)
                L.Rooms[k].Airlock = true;
            if (L.Rooms[k].Airlock && !outDoor)
                L.Notes.Add($"{L.Rooms[k].Name} has no door out: it can't work as an airlock");
        }
        L.Leak = new float[L.Rooms.Length];
        L.Sample();
        // The service network (ShipDesigner/DesignNetwork.Route.cs): routed from the design as the designer routes it, so every peer's ship
        // carries the same graph with nothing on the wire (its node and edge indices are what later phases send).
        L.RouteLater(d, check); // (routed when first asked: AirLayout.Network)
        return L;
    }

    /// <summary>The element id of the leaf a doorway the designer added between rooms <paramref name="a"/> and <paramref name="b"/> (room ids) gets.</summary>
    internal static string AutoDoorId(int a, int b) => $"adoor{Math.Min(a, b)}.{Math.Max(a, b)}";

    /// <summary>The compartments whose boxes meet the box <paramref name="lo"/>..<paramref name="hi"/>.</summary>
    private static List<int> NearComps(AirLayout L, Vector3 lo, Vector3 hi)
    {
        var o = new List<int>();
        for (var k = 0; k < L.Rooms.Length; k++)
            foreach (var (mn, mx, _) in L.Rooms[k].Boxes)
                if (mn.X <= hi.X && mx.X >= lo.X && mn.Y <= hi.Y && mx.Y >= lo.Y && mn.Z <= hi.Z && mx.Z >= lo.Z && !o.Contains(k))
                    o.Add(k);
        return o;
    }

    /// <summary>A socket's way out of compartment <paramref name="a"/>: through each of its leaves (each its share of the opening), its glass, or open.</summary>
    private static void SocketWays(AirLayout L, ShipDesign d, List<Element> els, DesignScene.Way w, int a, Vector3 at,
        Action<int, int, AirWayKind, float, Vector3, string?, string, string?> add, HashSet<string> used, Dictionary<string, Element> byId)
    {
        var pi = d.Pieces.FindIndex(p => p.Id == w.Piece);
        if (pi < 0 || a < 0)
            return;
        var p = d.Pieces[pi];
        // The copy of the piece this way is of: its element nearest the way's spot on the skin.
        var baseId = $"p{pi}";
        Element? copy = null;
        var best = float.MaxValue;
        foreach (var e in els)
            if (e.Kind == "piece" && !e.Id.EndsWith(FrameSuffix, StringComparison.Ordinal) && (e.Id == baseId || e.Id.StartsWith(baseId + ".", StringComparison.Ordinal) && e.Id.IndexOf('.', baseId.Length + 1) < 0))
            {
                var dd = Vector3.DistanceSquared((e.BoxMin + e.BoxMax) * 0.5f, at);
                if (dd < best)
                    (best, copy) = (dd, e);
            }
        if (copy == null)
            return;
        var area = (float)w.Area;
        if (w.Kind == "glass")
        {
            used.Add(copy.Id);
            add(a, -1, AirWayKind.Glass, area, at, copy.Id, p.Kind.ToLowerInvariant(), null);
            return;
        }
        if (DesignHangar.IsDeck(p.Kind) && DesignHangar.Of(p) == null)
        {
            // A lift platform's deck or a ramp deck: it plugs its opening while stowed (DesignParts.Systems.cs HangarLeaves).
            var car = $"lift{copy.Id.Replace('.', '_')}.car";
            if (byId.ContainsKey(car))
            {
                used.Add(car);
                add(a, -1, AirWayKind.Joint, area, at, car, p.Kind.ToLowerInvariant(), null);
                return;
            }
        }
        var leaves = new List<Element>();
        foreach (var e in els)
            if (e.Door != null && e.Door.Gear == 0 && e.Kind != "ladder" && e.Id.StartsWith(copy.Id + ".", StringComparison.Ordinal) && !used.Contains(e.Id))
                leaves.Add(e);
        // A boarding hatch's or a docking collar's way through a room's floor has a cover there as well (in series with the lid).
        string? cover = null;
        if (w.Q is { } q && DesignScene.IsHole(q))
        {
            var bq = float.MaxValue;
            foreach (var e in els)
                if (e.Id.StartsWith("cover", StringComparison.Ordinal) && !used.Contains(e.Id) && Vector3.DistanceSquared((e.BoxMin + e.BoxMax) * 0.5f, V(q)) is var dq && dq < bq && dq < 4f)
                    (bq, cover) = (dq, e.Id);
            if (cover != null)
                used.Add(cover);
        }
        if (leaves.Count == 0)
        {
            if (cover != null)
                add(a, -1, AirWayKind.Door, area, at, cover, p.Kind.ToLowerInvariant() + " cover", null);
            else
            {
                add(a, -1, AirWayKind.Open, area, at, null, p.Kind.ToLowerInvariant() + " (no door)", null);
                L.Notes.Add($"{p.Kind} has no door: it opens {L.Rooms[a].Name} to space");
            }
            return;
        }
        foreach (var e in leaves)
        {
            used.Add(e.Id);
            add(a, -1, AirWayKind.Door, area / leaves.Count, (e.BoxMin + e.BoxMax) * 0.5f, e.Id, p.Kind.ToLowerInvariant(), cover);
        }
    }

    /// <summary>A room's air volume: its box, or for a room out to the hull its walls' width integrated along it and up it.</summary>
    private static float RoomVolume(ShipDesign d, Room r)
    {
        var b = d.Box(r);
        var box = (float)((b[1] - b[0]) * (b[3] - b[2]) * (b[5] - b[4]));
        if (!r.ToHull || d.Stacked)
            return MathF.Max(0.5f, box);
        var dk = d.DeckOf(r);
        const int along = 12, up = 4;
        double sum = 0;
        for (var i = 0; i < along; i++)
            for (var j = 0; j < up; j++)
            {
                var v = r.Z0 + (r.Z1 - r.Z0) * (i + 0.5) / along;
                var (l, rr) = DesignScene.Edges(d, r, v, dk.Height * (j + 0.5) / up);
                sum += Math.Max(0, rr - l);
            }
        return MathF.Max(0.5f, (float)(sum / (along * up) * (r.Z1 - r.Z0) * dk.Height));
    }
}
