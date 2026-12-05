using System.Numerics;
using System.Text.Json.Nodes;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// A design's Ship reactor (Sean, 2026-12-03: "One Reactor piece in the Ship Designer takes any saved or ready reactor design (any
/// layout); its size comes from the design"; the piece is <see cref="DesignReactors"/>). The design it takes (a ready one of
/// <see cref="ReactorDesign.Starts"/> by name, or a player's own carried as its blueprint's text) is built once in a world of its own,
/// as the Reactor Designer builds it (<see cref="ReactorDesign.Text"/>), and kept as a plan: each part's place and turn, its welds by
/// socket, which parts stand on the deck, and its steam pipes. On a design the deck is left out: the room's floor is the plant's deck.
/// <list type="bullet">
/// <item>The piece's element is the first part on the floor; every other part is an element of its own, the real part, at its place in
/// the design turned by the piece's square turn, welded as the design welds it (each by its own sockets, <see cref="WeldBy"/>). Every
/// part that stood on the deck is welded to the floor's band by the socket it stood by.</item>
/// <item>Its steam pipes are laid once the body is built (<see cref="ReactorPipes"/>), along the design's own nodes.</item>
/// <item>Its Reactor Injectors take the design's fuel: a design's tanks are plumbed to them (Construct.FuelReaches), as to its drives.</item>
/// </list>
/// The plan's shape (bounds, mass, rating, each part's frame) is what the designer places and draws (<see cref="DesignReactors.Shapes"/>).
/// </summary>
public static partial class DesignParts
{
    /// <summary>A reactor design built once: its parts (design frame, deck left out) and how they join.</summary>
    private sealed class ReactorPlan
    {
        public readonly DesignReactors.Shape Shape = new();
        public readonly List<(string Part, Vector3 Pos, byte Rot)> Parts = [];
        public readonly List<(int A, int Sa, int B, int Sb)> Welds = [];
        public readonly List<(int Part, int Sock)> Floor = []; // (what stood on the deck, by the socket it stood by)
        public readonly List<(int From, byte FromPort, int To, byte ToPort, (Vector3 Pos, int Host)[] Nodes)> Pipes = [];
    }

    private const int MaxReactorPlans = 64;
    private static readonly Dictionary<string, ReactorPlan> ReactorPlans = new(StringComparer.Ordinal);

    /// <summary>The design a Ship reactor names: a player's own from its text, else a ready one by name. Null and why when neither.</summary>
    public static ReactorDesign? ReactorDesignOf(string name, string text, out string why)
    {
        if (text.Length > 0)
        {
            if (ReactorDesign.FromText(text, out why) is not { } d)
                return null;
            d.Name = name;
            return d;
        }
        foreach (var s in ReactorDesign.Starts)
            if (s.Name == name)
            {
                why = "";
                return s.Copy();
            }
        why = $"there is no ready reactor design called \"{name}\"";
        return null;
    }

    /// <summary>A design's text as a ship carries it (<see cref="Piece.ModuleDesign"/>): its blueprint without its description or spaces.</summary>
    public static string ReactorCarried(ReactorDesign d)
    {
        var o = JsonNode.Parse(d.Text())!.AsObject();
        o.Remove("description");
        return o.ToJsonString();
    }

    private static ReactorPlan ReactorPlanOf(string name, string text)
    {
        var key = name + "\n" + text;
        lock (ReactorPlans)
        {
            if (ReactorPlans.TryGetValue(key, out var have))
                return have;
            if (ReactorPlans.Count >= MaxReactorPlans)
                ReactorPlans.Clear();
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = MakeReactorPlan(name, text);
            ReactorPlans[key] = plan;
            Console.WriteLine($"[design] the reactor design \"{name}\" built for ships in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms: {plan.Parts.Count} parts, {plan.Pipes.Count} steam pipes");
            if (plan.Shape.Refused.Length > 0)
                Console.WriteLine($"[design] REFUSED the reactor design \"{name}\": {plan.Shape.Refused}");
            return plan;
        }
    }

    private static DesignReactors.Shape? ReactorShape(string name, string text) => ReactorPlanOf(name, text).Shape;

    private static ReactorPlan MakeReactorPlan(string name, string text)
    {
        var plan = new ReactorPlan();
        var s = plan.Shape;
        if (ReactorDesignOf(name, text, out var why) is not { } d)
        {
            s.Refused = why;
            return plan;
        }
        var check = ReactorDesignCheck.Run(d);
        if (check.Refused is { } refused)
        {
            s.Refused = refused;
            return plan;
        }
        s.Mw = check.Stack.Rated;
        s.Stacks = d.Stacks.Count;
        var probe = d.Copy();
        probe.Name = "Reactor design";
        var world = new ConstructWorld { CreativeRecycling = true };
        var c = ConstructBuild.Build(world, ConstructBuild.ParseBlueprint(probe.Text(), "ship reactor"), Vector3.Zero, Quaternion.Identity, out var whyNot);
        if (c == null)
        {
            s.Refused = $"it doesn't build: {whyNot}";
            return plan;
        }
        try
        {
            var of = new int[c.PartCount]; // (each part's index in the plan; -1 the deck)
            var deck = -1;
            for (var i = 0; i < c.PartCount; i++)
            {
                var def = c.DefOf(i);
                if (Array.IndexOf(ReactorDesign.Decks, def.Name) >= 0)
                {
                    (of[i], deck) = (-1, i);
                    continue;
                }
                of[i] = plan.Parts.Count;
                plan.Parts.Add((def.Name, c.Parts[i].Pos, c.Parts[i].Rot));
            }
            for (var k = 0; k < c.LinkCount; k++)
            {
                var l = c.Links[k];
                if (l.A == deck && of[l.B] >= 0)
                    plan.Floor.Add((of[l.B], l.SB));
                else if (l.B == deck && of[l.A] >= 0)
                    plan.Floor.Add((of[l.A], l.SA));
                else if (of[l.A] >= 0 && of[l.B] >= 0)
                    plan.Welds.Add((of[l.A], l.SA, of[l.B], l.SB));
            }
            if (deck < 0 && plan.Parts.Count > 0)
                plan.Floor.Add((0, DownSocket(c.DefOf(0), c.Parts[0].Rot))); // (one lying stack: its first piece on the floor by the socket facing down)
            for (var r = 0; r < c.RouteCount; r++)
            {
                var rt = c.Routes[r];
                if (rt.Type != RouteType.Pipe || rt.Parent != CRoute.NoParent || rt.From >= c.PartCount || rt.To >= c.PartCount || of[rt.From] < 0 || of[rt.To] < 0)
                    continue;
                var nodes = new (Vector3, int)[rt.Count];
                for (var n = 0; n < rt.Count; n++)
                {
                    var nd = c.RouteNodes[rt.Start + n];
                    nodes[n] = (nd.Pos, nd.Host < c.PartCount && of[nd.Host] >= 0 ? of[nd.Host] : of[rt.From]);
                }
                plan.Pipes.Add((of[rt.From], rt.FromPort, of[rt.To], rt.ToPort, nodes));
            }
            // Its shape for the designer: each part's frame and bounds, its mass.
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var (part, pos, rot) in plan.Parts)
            {
                if (ConstructParts.Find(part) is not { } t)
                    continue;
                var q = Rot24.Quat(rot);
                var mid = pos + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, q);
                var half = Rot24.ApplyHalf(rot, (t.BoundsMax - t.BoundsMin) * 0.5f);
                (lo, hi) = (Vector3.Min(lo, mid - half), Vector3.Max(hi, mid + half));
                s.Kg += t.Mass;
                Vector3 x = Vector3.Transform(Vector3.UnitX, q), y = Vector3.Transform(Vector3.UnitY, q), z = Vector3.Transform(Vector3.UnitZ, q);
                s.Parts.Add((part, [pos.X, pos.Y, pos.Z], [x.X, x.Y, x.Z], [y.X, y.Y, y.Z], [z.X, z.Y, z.Z]));
            }
            if (plan.Parts.Count == 0)
                s.Refused = "it has no pieces";
            else
                (s.Min, s.Max) = ([lo.X, lo.Y, lo.Z], [hi.X, hi.Y, hi.Z]);
        }
        finally
        {
            world.Remove(c);
        }
        return plan;
    }

    /// <summary>A part's plain socket that faces down most, turned by <paramref name="rot"/> (0 when it has none).</summary>
    private static int DownSocket(ConstructPartDef t, byte rot)
    {
        var q = Rot24.Quat(rot);
        var (best, sock) = (float.MaxValue, 0);
        for (var s = 0; s < t.Sockets.Length; s++)
        {
            if (t.Sockets[s].Kind != SocketKind.Struct)
                continue;
            var up = Vector3.Transform(ConstructParts.DirVector(t.Sockets[s].Dir), q).Y;
            if (up < best)
                (best, sock) = (up, s);
        }
        return sock;
    }

    /// <summary>This file's kind: the Ship reactor.</summary>
    private static void RegisterReactor(KindTable k) => k.Piece(DesignReactors.Kind, ShipReactorPiece);

    private static void ShipReactorPiece(in PieceAt a)
    {
        var (p, e, els) = (a.P, a.E, a.Els);
        var name = DesignReactors.NameOf(p);
        var plan = ReactorPlanOf(name, p.ModuleDesign);
        if (plan.Shape.Refused.Length > 0 || plan.Floor.Count == 0)
        {
            Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id} ({name}): {(plan.Shape.Refused.Length > 0 ? plan.Shape.Refused : "nothing stands on its floor")}; it is made as structure");
            return;
        }
        // The piece's square turn (the designer draws by the same axes: DesignReactors.Draw), the design's frame into the ship's.
        var (sx, sy, sz) = DesignCatalogue.Axes(a.W);
        var turn = Rot24.Quat(Facing(V(sz), V(sy)));
        var f = DesignReactors.Foot(plan.Shape);
        var foot = new Vector3((float)f[0], (float)f[1], (float)f[2]);
        // A mirrored copy (its place left-handed: DesignParts.Mirror) mirrors the layout across the design's x, as the designer draws it:
        // each place's x flipped and each part's turn mirrored about its own x (M R M, a true turn), so the pieces, which are alike across
        // their own x, lie as the mirror image; a weld or pipe by a socket goes by the socket at the mirrored place (an Exchanger's
        // "right" mount for its "left").
        var mirrored = Vector3.Dot(Vector3.Cross(V(a.W.X), V(a.W.Y)), V(a.W.Z)) * Vector3.Dot(Vector3.Cross(V(sx), V(sy)), V(sz)) < 0;
        var mx = new Vector3(mirrored ? -1 : 1, 1, 1);
        foot *= mx;
        var band = e.Links.Count > 0 ? e.Links[0] : -1; // (the floor's band it was welded to: DesignParts.Pieces.cs)
        var first = plan.Floor[0].Part;
        var elOf = new int[plan.Parts.Count];
        for (var i = 0; i < plan.Parts.Count; i++)
        {
            var (part, pos, rot) = plan.Parts[i];
            if (ConstructParts.Find(part) is not { } t)
            {
                Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}'s \"{part}\": the game has no such part; it is left out");
                elOf[i] = -1;
                continue;
            }
            var q = mirrored ? MirrorTurn(rot) : Rot24.Quat(rot);
            var wr = Rot24.Nearest(Quaternion.Concatenate(q, turn), out _);
            var at = a.O + Vector3.Transform(pos * mx - foot, turn);
            var wq = Rot24.Quat(wr);
            var bmid = at + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, wq);
            var bhalf = Rot24.ApplyHalf(wr, (t.BoundsMax - t.BoundsMin) * 0.5f);
            var x = i == first ? e : new Element { Id = $"{e.Id}.r{i}", Kind = "piece", Name = p.Kind };
            x.Boxes = [new ElementBox(bmid - bhalf, bmid + bhalf)];
            (x.BoxMin, x.BoxMax) = (bmid - bhalf, bmid + bhalf);
            x.Hulls = []; // (the real part collides as itself)
            x.Points = null;
            x.Runs = null;
            x.Mesh = null; // (and draws as itself)
            x.Kg = t.Mass;
            (x.Rot, x.Real, x.StoreAt, x.RealSocket) = (wr, part, at, 0);
            if (i == first)
                elOf[i] = a.At;
            else
            {
                els.Add(x);
                elOf[i] = els.Count - 1;
            }
        }
        if (elOf[first] < 0)
            return;
        int Sock(int part, int sock) => mirrored ? MirrorSocket(plan.Parts[part].Part, sock) : sock;
        e.RealSocket = Sock(first, plan.Floor[0].Sock); // (its weld to the band)
        foreach (var (pa, sa, pb, sb) in plan.Welds)
            if (elOf[pa] >= 0 && elOf[pb] >= 0)
                WeldBy(els, elOf[pa], Sock(pa, sa), elOf[pb], Sock(pb, sb));
        foreach (var (part, sock) in plan.Floor)
            if (part != first && elOf[part] >= 0 && band >= 0)
                WeldBy(els, band, 0, elOf[part], Sock(part, sock));
        var o = a.O;
        if (plan.Pipes.Count > 0)
            e.ReactorPipes = [.. plan.Pipes.Where(r => elOf[r.From] >= 0 && elOf[r.To] >= 0).Select(r =>
                (elOf[r.From], r.FromPort, elOf[r.To], r.ToPort, r.Nodes.Select(n => (o + Vector3.Transform(n.Pos * mx - foot, turn), elOf[n.Host] >= 0 ? elOf[n.Host] : elOf[r.From])).ToArray()))];
    }

    /// <summary>A part's turn mirrored about the design's x (M R M with M = diag(-1, 1, 1): a true turn, the mirror image of a part alike across its own x).</summary>
    private static Quaternion MirrorTurn(byte rot)
    {
        var r = Matrix4x4.CreateFromQuaternion(Rot24.Quat(rot));
        (r.M12, r.M13, r.M21, r.M31) = (-r.M12, -r.M13, -r.M21, -r.M31);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
    }

    /// <summary>The socket of <paramref name="part"/> at the place of <paramref name="sock"/> mirrored across the part's own x (itself when none is there).</summary>
    private static int MirrorSocket(string part, int sock)
    {
        if (ConstructParts.Find(part) is not { } t || sock < 0 || sock >= t.Sockets.Length)
            return sock;
        var at = t.Sockets[sock].At * new Vector3(-1, 1, 1);
        var (best, pick) = (0.02f, sock);
        for (var s = 0; s < t.Sockets.Length; s++)
            if (t.Sockets[s].Kind == t.Sockets[sock].Kind && Vector3.Distance(t.Sockets[s].At, at) is var d && d < best)
                (best, pick) = (d, s);
        return pick;
    }

    /// <summary>Server, as the body is built: each Ship reactor's steam pipes, along the design's own nodes. Returns how many it laid.</summary>
    private static int ReactorPipes(ConstructWorld world, Construct c, Made made, int[] partOf)
    {
        var laid = 0;
        for (var k = 0; k < made.Elements.Count; k++)
        {
            if (made.Elements[k].ReactorPipes is not { } pipes)
                continue;
            foreach (var (from, fromPort, to, toPort, pts) in pipes)
            {
                var nodes = new CRouteNode[Math.Min(pts.Length, Construct.MaxNodesPerRoute)]; // (once, as the body is built)
                for (var n = 0; n < nodes.Length; n++)
                    nodes[n] = new CRouteNode { Pos = ConstructWorld.Quantise(pts[n].Pos), Host = (ushort)partOf[pts[n].Host] };
                if (ConstructRoutes.CheckEnds(world, c, RouteType.Pipe, partOf[from], fromPort, CRoute.NoParent, 0, default, 0, partOf[to], toPort) is { } no)
                {
                    Console.WriteLine($"[design] a steam pipe of {made.Elements[k].Id} in \"{made.E.Name}\" is refused: {no}");
                    continue;
                }
                if (ConstructRoutes.Add(world, c, RouteType.Pipe, partOf[from], fromPort, CRoute.NoParent, 0, default, nodes, partOf[to], toPort) < 0)
                {
                    Console.WriteLine($"[design] \"{made.E.Name}\": no room for {made.Elements[k].Id}'s steam pipes");
                    return laid;
                }
                laid++;
            }
        }
        return laid;
    }

    public sealed partial class Element
    {
        /// <summary>A Ship reactor's steam pipes, laid once the body is built (<see cref="ReactorPipes"/>): elements, ports and nodes (design frame, each on an element). Null: none.</summary>
        public (int From, byte FromPort, int To, byte ToPort, (Vector3 Pos, int Host)[] Nodes)[]? ReactorPipes;
    }
}
