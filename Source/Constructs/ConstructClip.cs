using System.Globalization;
using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>Where a group of parts goes: free at a world pose (of the clip's origin), or square onto a free socket of a construct.</summary>
public struct ClipPlace
{
    public bool Attach;
    public Vector3 Pos; // free: the clip's origin in the world
    public Quaternion Rot; // free: its turn
    public ushort Body, Part; // attached: the construct and the part
    public byte Socket; // ...the free socket on it
    public ushort ClipPart; // ...and the clip's part (in the clip's order) and socket that mate it
    public byte ClipSocket, Spin;
    public bool OnGround; // free, on this PC only: resting on the ground, sent as a world point (not in the rider's frame: Game.WriteRiderPose)
}

/// <summary>
/// A group of parts held apart from the world (docs/sandbox/CONSTRUCTS.md, "Build stations"): a construct in a world of its
/// own, in the order a blueprint would build it, its parts' numbers those of the rest frame they came from. Both the Selector
/// Station's copy and the Blueprint Desk's stamp are one of these: <see cref="ConstructWorld.CopyPiece"/> makes it from a
/// selection, <see cref="ConstructBuild.BuildSteps"/> from a blueprint, and a copy of it goes into the real world the same way.
/// The same selection gives the same clip on the server and a client, so the client's ghost is what the server will place.
/// </summary>
public sealed partial class ConstructClip
{
    /// <summary>The most a blueprint or a clip holds: one construct.</summary>
    public const int MaxParts = Construct.MaxParts;

    public readonly ConstructWorld World = new();
    public Construct Body = null!;
    public Vector3 Origin; // the point the pose places (the middle of its bounds, on the 1 cm grid), in Body's frame
    public Vector3 Min, Max; // its bounds round every part, in Body's frame
    public string Name = "";
    public bool BaseFrozen; // its source's base was frozen ("frozenBase" in a blueprint)
    public int LinksLeftOut; // routed links of its source with an end outside the selection

    public int Parts => Body.PartCount;

    private ConstructClip()
    {
    }

    /// <summary>
    /// The clip of <paramref name="items"/> of <paramref name="src"/>. Null, with why. Their order is a walk over their links
    /// from the first base part, each part after one it hangs on, so a blueprint's steps can follow it.
    /// </summary>
    public static ConstructClip? Capture(Construct src, ReadOnlySpan<ushort> items, out string why, ConstructWorld? srcWorld = null)
    {
        var clip = new ConstructClip();
        if (srcWorld != null)
            ConstructStoreVolume.FollowBins(srcWorld, src); // (a bin's Material and Fill say what it holds: a creative paste fills it so)
        var body = clip.World.CopyPiece(src, WalkOrder(src, items), Vector3.Zero, Quaternion.Identity, out why, srcWorld); // (ropes and springs with both ends in the selection come along)
        if (body == null)
            return null;
        clip.LinksLeftOut = LeftOut(src, items) - body.RouteCount;
        clip.BaseFrozen = src.Frozen;
        clip.Set(body);
        return clip;
    }

    /// <summary>The clip of a construct built on a world of its own (a blueprint's build): that construct is the clip.</summary>
    public static ConstructClip Of(Construct body, string name, ConstructWorld? srcWorld = null)
    {
        var clip = new ConstructClip { Name = name, BaseFrozen = body.Frozen };
        if (srcWorld != null)
            ConstructStoreVolume.FollowBins(srcWorld, body);
        var copy = clip.World.CopyPiece(body, WalkOrder(body, AllOf(body)), Vector3.Zero, Quaternion.Identity, out _, srcWorld);
        clip.Set(copy ?? throw new InvalidOperationException("a built construct copies"));
        return clip;
    }

    /// <summary>The routed links on or touching these parts.</summary>
    private static int LeftOut(Construct c, ReadOnlySpan<ushort> items)
    {
        var on = new bool[c.PartCount];
        foreach (var i in items)
            on[i] = true;
        var n = 0;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            var src = r.Source;
            if (r.To < on.Length && on[r.To] || src < on.Length && on[src])
                n++;
        }
        return n;
    }

    private static ushort[] AllOf(Construct c)
    {
        var all = new ushort[c.PartCount];
        for (var i = 0; i < all.Length; i++)
            all[i] = (ushort)i;
        return all;
    }

    private void Set(Construct body)
    {
        Body = body;
        Bounds(body, AllOf(body), out Min, out Max);
        Origin = OriginOf(Min, Max);
    }

    /// <summary>The bounds of some parts in their construct's rest frame (a merged part's whole shape).</summary>
    public static void Bounds(Construct c, ReadOnlySpan<ushort> items, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        foreach (var i in items)
        {
            c.PartBounds(i, out var a, out var b);
            min = Vector3.Min(min, a);
            max = Vector3.Max(max, b);
        }
    }

    public static Vector3 OriginOf(Vector3 min, Vector3 max) => ConstructWorld.Quantise((min + max) * 0.5f);

    /// <summary>Where Body's origin goes for the clip's origin to be at <paramref name="pos"/>, turned <paramref name="rot"/>.</summary>
    public static Vector3 BodyPos(Vector3 origin, Vector3 pos, Quaternion rot) => pos - Vector3.Transform(origin, rot);

    /// <summary>
    /// The parts in build order: from the first part on the base frame, then along links: a link is walked from a joint part
    /// into what hangs on it, never back; a freeform weld from its anchor; a part nothing reaches starts a walk of its own.
    /// </summary>
    public static int[] WalkOrder(Construct c, ReadOnlySpan<ushort> items)
    {
        var inSet = new bool[c.PartCount];
        foreach (var i in items)
            inSet[i] = true;
        var order = new int[items.Length];
        var seen = new bool[c.PartCount];
        var n = 0;
        var head = 0;
        // Roots first: the lowest segment, the construct's own root before any other.
        var lowest = int.MaxValue;
        foreach (var i in items)
            lowest = Math.Min(lowest, c.Parts[i].Seg);
        void Walk(int start, int[] into)
        {
            seen[start] = true;
            into[n++] = start;
            while (head < n)
            {
                int at = into[head++];
                for (var e = c.FirstLink(at); e >= 0; e = c.NextLink(e))
                {
                    int o = c.OtherEnd(e);
                    if (!inSet[o] || seen[o] || !Hangs(c, at, o))
                        continue;
                    if (OnCentre(c, at, e) && !MembersSeen(c, at, seen))
                        continue; // (a part on a merged receiver's centre socket waits for the whole square: its step names a socket only the merge has)
                    seen[o] = true;
                    into[n++] = o;
                }
                if (head == n)
                    for (var k = 0; k < n && head == n; k++)
                        if (c.MergeLead(into[k]) && MembersSeen(c, into[k], seen) && CentreWaiting(c, into[k], inSet, seen))
                            head = k; // (the square is whole now: walk the lead's centre parts from it again)
                for (var j = 0; j < c.JointCount; j++)
                {
                    ref var jt = ref c.Joints[j];
                    if (jt.Freeform && !jt.Cut && jt.Hinge == at && jt.Child < inSet.Length && inSet[jt.Child] && !seen[jt.Child])
                    {
                        seen[jt.Child] = true;
                        into[n++] = jt.Child;
                    }
                }
            }
        }
        if (c.Root >= 0 && c.Root < inSet.Length && inSet[c.Root] && c.Parts[c.Root].Seg == lowest)
            Walk(c.Root, order);
        foreach (var i in items)
            if (!seen[i] && c.Parts[i].Seg == lowest)
                Walk(i, order);
        // What only joints reach, with the joint part left behind, or a walk the rule above stopped: each starts its own.
        for (var pass = 0; pass <= c.JointCount && n < order.Length; pass++)
            foreach (var i in items)
                if (!seen[i])
                {
                    Walk(i, order);
                    break;
                }
        return order;
    }

    /// <summary>Is link entry <paramref name="e"/> of part <paramref name="at"/> on one of its centre sockets (a merged receiver's lead: ConstructMerge.cs)?</summary>
    private static bool OnCentre(Construct c, int at, int e)
    {
        if (!c.MergeLead(at))
            return false;
        ref var l = ref c.Links[e >> 1];
        return ((e & 1) != 0 ? l.SB : l.SA) >= c.DefOf(at).Sockets.Length;
    }

    /// <summary>Does a part of the set still wait on a centre socket of <paramref name="lead"/>?</summary>
    private static bool CentreWaiting(Construct c, int lead, bool[] inSet, bool[] seen)
    {
        for (var e = c.FirstLink(lead); e >= 0; e = c.NextLink(e))
            if (OnCentre(c, lead, e) && c.OtherEnd(e) is var o && inSet[o] && !seen[o] && Hangs(c, lead, o))
                return true;
        return false;
    }

    /// <summary>Has the walk reached every cell of the merge <paramref name="lead"/> leads?</summary>
    private static bool MembersSeen(Construct c, int lead, bool[] seen)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.MergeOf[i] == c.MergeOf[lead] && !seen[i])
                return false;
        return true;
    }

    /// <summary>May a build go from part <paramref name="from"/> to linked part <paramref name="to"/>: the same segment, or down into what hangs on from's joint.</summary>
    private static bool Hangs(Construct c, int from, int to)
    {
        var a = c.Parts[from].Seg;
        var b = c.Parts[to].Seg;
        if (a == b)
            return true;
        return b > 0 && c.Joints[b - 1].Hinge == from;
    }

    // ---- Attaching -----------------------------------------------------------------------------------------------

    /// <summary>
    /// How the clip goes onto a free socket: <paramref name="turn"/> and <paramref name="offset"/> take its body frame into the
    /// target's rest frame. Null, or why not: the same rules as a part going on (kind, class, free, a joint's base).
    /// </summary>
    public string? AttachPose(Construct target, int part, int socket, int clipPart, int clipSocket, int spin, out byte turn, out Vector3 offset)
    {
        turn = 0;
        offset = default;
        if (part < 0 || part >= target.PartCount || socket < 0 || socket >= target.DefOf(part).Sockets.Length)
            return "no such socket";
        if (clipPart < 0 || clipPart >= Body.PartCount || clipSocket < 0 || clipSocket >= Body.DefOf(clipPart).Sockets.Length)
            return "no such socket";
        if (target.Parts[part].Seg != 0)
            return "that part is on a joint: attach to the body";
        if (target.Parts[part].Broken)
            return "that part is wrecked";
        if (target.SocketUsed(part, socket) || Body.SocketUsed(clipPart, clipSocket))
            return "something is already attached there";
        var ts = target.DefOf(part).Sockets[socket];
        var cs = Body.DefOf(clipPart).Sockets[clipSocket];
        if (ts.Kind != SocketKind.Struct || cs.Kind != SocketKind.Struct)
            return "those don't fit together";
        if (ts.Class != cs.Class)
            return $"that's a {ConstructParts.ClassNames[ts.Class]} socket and this a {ConstructParts.ClassNames[cs.Class]} one";
        target.SocketAt(part, socket, out var at, out var dir);
        Body.SocketAt(clipPart, clipSocket, out var own, out var ownDir);
        Span<byte> turns = stackalloc byte[4];
        var n = ConstructBuild.SpinTurns(ownDir, dir, turns);
        if (n == 0)
            return "no turn fits";
        turn = turns[((spin % n) + n) % n];
        offset = ConstructWorld.Quantise(at - Rot24.Apply(turn, own));
        return null;
    }

    /// <summary>
    /// Why the clip's flush shell pods can't go where it lands on <paramref name="target"/>, or null: a pod's body past the surface
    /// it sinks into must be clear, as placing one by hand asks (ConstructShellPod.BodyRefusal; with the pasted parts not yet there).
    /// </summary>
    public string? PodRefusal(Construct target, byte turn, Vector3 offset)
    {
        for (var i = 0; i < Body.PartCount; i++)
        {
            var d = Body.DefOf(i);
            ref var p = ref Body.Parts[i];
            if (d.ShellPod is not { Flush: true } || p.Seg != 0)
                continue;
            if (ConstructShellPod.BodyRefusal(target, d, offset + Rot24.Apply(turn, p.Pos), Rot24.Compose(turn, p.Rot), 0) is { } why)
                return why;
        }
        return null;
    }

    /// <summary>Does any part land in one of <paramref name="target"/>'s (its body frame's parts, a centimetre of slack, skipping marked parts)? <paramref name="from"/>: the clip part to look at next; stops after <paramref name="count"/>.</summary>
    public bool Overlaps(Construct target, byte turn, Vector3 offset, bool[]? skip = null, int from = 0, int count = int.MaxValue)
    {
        var hits = Construct.PartScratch;
        for (var i = from; i < Body.PartCount && i - from < count; i++)
        {
            var d = Body.DefOf(i);
            ref var p = ref Body.Parts[i];
            var pos = offset + Rot24.Apply(turn, p.Pos);
            var rot = Rot24.Compose(turn, p.Rot);
            for (var b = 0; b < ConstructBuild.PlaceSolids(d); b++) // (a flush pod: its lid)
            {
                var bc = pos + Rot24.Apply(rot, d.Boxes[b].Center);
                var bh = Rot24.ApplyHalf(rot, d.Boxes[b].Half) - new Vector3(0.01f);
                var near = target.PartsInBox(bc - bh, bc + bh, hits);
                for (var h = 0; h < near; h++)
                {
                    var o = hits[h];
                    if (skip != null && o < skip.Length && skip[o] || target.Parts[o].Seg != 0)
                        continue;
                    var od = target.DefOf(o);
                    for (var k = 0; k < od.SolidBoxes; k++)
                    {
                        target.BoxOf(o, k, out var oc, out var oh);
                        if (MathF.Abs(bc.X - oc.X) < bh.X + oh.X && MathF.Abs(bc.Y - oc.Y) < bh.Y + oh.Y && MathF.Abs(bc.Z - oc.Z) < bh.Z + oh.Z)
                            return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>A part's place as free placement sees it: the pose of Body given where the clip's origin goes.</summary>
    public FreePlacement PartPlace(int i, Vector3 bodyPos, Quaternion rot)
    {
        ref var p = ref Body.Parts[i];
        return new FreePlacement { Pos = bodyPos + Vector3.Transform(p.Pos, rot), Rot = rot, Turn = p.Rot };
    }

    /// <summary>How many of each part it takes, by part id (this machine's: extrusions are their run-time ids).</summary>
    public Dictionary<ushort, int> Cost()
    {
        var cost = new Dictionary<ushort, int>();
        for (var i = 0; i < Body.PartCount; i++)
        {
            var id = Body.Parts[i].Def;
            if (Body.Parts[i].D.ToolOnly)
                continue; // (a cylinder's head comes with its connector, which a paste doesn't charge for)
            cost[id] = cost.GetValueOrDefault(id) + 1;
        }
        return cost;
    }

    // ---- As a blueprint ------------------------------------------------------------------------------------------

    /// <summary>
    /// The clip as a shipped-format blueprint's text (ConstructBuild.ParseBlueprint reads it): a step per part in the clip's order,
    /// each on the step it was reached from by the sockets they meet at, with where it stands ("at"); a part the walk reached by a
    /// freeform weld a "weld" step; one no link joins to the rest just stands there. Null, with why, for what the format can't hold.
    /// The links are written as they are ("exactLinks", each step's "also"), never left to the build: the clip's order isn't the order
    /// the parts went on, so a free socket that was never linked here could land on one a later step needs, and take it.
    /// </summary>
    public string? ToBlueprint(string name, string description, out string why, ClipUses? uses = null)
    {
        why = "";
        var c = Body;
        // The order: every part a step, as the clip has them; with uses (ConstructClipUses.cs) a use's parts are no steps: the use
        // stands in the order where its first part was, after a step (Key orders parts by that; Ref names a part as a step or a use's).
        var n = c.PartCount;
        var plan = uses is { Count: > 0 } ? uses : null;
        var steps = plan?.Steps ?? Identity(n);
        var origin = c.Parts[steps[0]].Pos;
        string Ref(int part) => plan == null ? part.ToString(CultureInfo.InvariantCulture) : plan.RefJson(part);
        int Key(int part) => plan == null ? part : plan.Key[part];
        var sb = new StringBuilder(c.PartCount * 96);
        sb.Append("{\n  \"format\": \"").Append(ConstructBuild.BlueprintFormat).Append("\",\n  \"name\": ").Append(Quote(name));
        if (description.Length > 0)
            sb.Append(",\n  \"description\": ").Append(Quote(description));
        if (ModuleBlueprints.BlockText(c) is { } module)
            sb.Append(",\n  \"module\": ").Append(module); // (one module, its plug and everything on its side: a module design, module-sockets.md 4.1)
        if (DesignParts.BlueprintBlock(c) is { } designs)
            sb.Append(",\n  \"shipDesigns\": ").Append(designs); // (ship designs its design parts are made from, ahead of the steps that name them: DesignParts.cs)
        sb.Append(",\n  \"exactLinks\": true,\n  \"steps\": [\n");
        var taken = new HashSet<(int, int)>(c.LinkCount); // (part, socket): what earlier steps hold (a socket can carry two links: only one is a step's way on)
        var fuseOf = new Dictionary<uint, int>(); // (fused units numbered 1, 2, ... in this blueprint: ConstructFuse.cs)
        for (var si = 0; si < steps.Length; si++)
        {
            var k = steps[si];
            ref var p = ref c.Parts[k];
            var d = c.DefOf(k);
            sb.Append("    { \"part\": ").Append(Quote(d.Name));
            int stepOn = -1, stepSocket = -1, stepOwn = -1;
            if (si == 0)
                sb.Append(", \"spin\": ").Append(p.Rot);
            else if (StepOn(k, taken, out var on, out var ts, out var ds, out var spin, ref why, Key))
            {
                (stepOn, stepSocket, stepOwn) = (on, ts, ds);
                taken.Add((k, ds)); // (its own socket is held too: a later part can't go on there, as the build would refuse)
                var td = c.DefOf(on);
                sb.Append(", \"on\": ").Append(Ref(on)).Append(", \"socket\": ").Append(Quote(ConstructMerge.SocketName(c, on, ts))).Append(", \"by\": ").Append(Quote(d.Sockets[ds].Name)).Append(", \"spin\": ").Append(spin);
                var at = c.FrameOf(p.Seg) == 0 ? p.Pos - origin : p.Pos; // (step 0 builds at the origin; a freeform piece's numbers are in its own frame)
                sb.Append(FormattableString.Invariant($", \"at\": [{at.X:0.##}, {at.Y:0.##}, {at.Z:0.##}]"));
            }
            else if (why.Length > 0)
                return null;
            else if (WeldOf(k, Key) is var weld and >= 0)
            {
                Freeform.StepPose(c, weld, out var wp, out var wr);
                if (c.FrameOf(c.Joints[weld].ParentSeg) == 0)
                    wp -= origin; // (step 0 builds at the origin)
                sb.Append(", \"weld\": ").Append(ConstructBuild.WeldJson(Ref(c.Joints[weld].Hinge), wp, wr));
            }
            else
            {
                // Nothing to fit it by: it stands where it is.
                var at = p.Pos - origin;
                sb.Append(", \"on\": 0, \"spin\": ").Append(p.Rot).Append(FormattableString.Invariant($", \"at\": [{at.X:0.##}, {at.Y:0.##}, {at.Z:0.##}]"));
            }
            AlsoLinks(sb, k, stepOn, stepSocket, stepOwn, taken, Key, Ref, plan);
            if (p.Setting != d.DefaultSetting)
                sb.Append(", \"setting\": ").Append(p.Setting);
            var cfg = ConstructConfig.ToJson(in p, d);
            if (cfg.Length > 0)
                sb.Append(", \"config\": ").Append(cfg);
            var msg = LogicText.ToJson(in p);
            if (msg.Length > 0)
                sb.Append(", \"text\": ").Append(msg);
            var media = ConstructMedia.ToJson(in p);
            if (media.Length > 0)
                sb.Append(", \"media\": ").Append(media);
            if (p.Orders is { Bill: false } && WorkOrders.TakesOrders(d))
                sb.Append(", \"ordersOnly\": true"); // (a machine with a queue, even an empty one, works orders only: the copy keeps that, never its own settings)
            if (ConstructPaint.IsSet(p.Paint))
                sb.Append(", \"paint\": \"").Append(ConstructPaint.ToHex(p.Paint)).Append('"');
            if (ConstructFinish.Name(p.Finish) is { Length: > 0 } finish)
                sb.Append(", \"finish\": \"").Append(finish).Append('"'); // (the texture paint tool's material, by name)
            if (p.Fuse != 0)
            {
                if (!fuseOf.TryGetValue(p.Fuse, out var unit))
                    fuseOf[p.Fuse] = unit = fuseOf.Count + 1;
                sb.Append(", \"fuse\": ").Append(unit); // (its fused unit, by number: a build gives it a new tag)
            }
            sb.Append(si + 1 < steps.Length ? " },\n" : " }\n");
        }
        sb.Append("  ]");
        if (plan != null)
            plan.UsesJson(sb, c, origin, taken);
        if (BaseFrozen)
            sb.Append(",\n  \"frozenBase\": true");
        if (c.FrozenPieces > 0)
        {
            sb.Append(",\n  \"frozenJoints\": [");
            var more = false;
            for (var j = 0; j < c.JointCount; j++)
                if (c.Joints[j].Frozen && (j == 0 || c.Joints[j - 1].Hinge != c.Joints[j].Hinge) && (plan == null || !plan.InUse(c.Joints[j].Hinge)))
                {
                    sb.Append(more ? ", " : "").Append(Ref(c.Joints[j].Hinge));
                    more = true;
                }
            sb.Append(']');
        }
        // Roller Tile runs' conveyors and turntable crossings are left out: the server lays them again from the tiles on any build
        // (RollerRuns.Sync), as for the shipped works, and they would not build back as links (a run's one span is its whole length,
        // past MaxSegment; a one-tile run starts and ends on its tile). Sean, 2026-11-29: an Extruder cell pasted fine but refused
        // Save as blueprint ("a segment reaches at most 8 m: add a node").
        bool Skip(int k) => RollerRuns.IsRun(c, k, anyWeld: true) || RollerRuns.IsCrossing(c, k) || plan != null && plan.InsideOne(k);
        if (c.RouteCount > 0)
            sb.Append(",\n  \"links\": ").Append(ConstructRoutes.LinksJson(c, origin, saved: true, plan == null ? null : Ref, Skip));
        if (World.ConnectorsJson(c) is { Length: > 0 } connectors)
            sb.Append(",\n  \"connectors\": ").Append(connectors);
        if (World.NoCollidesJson(c) is { Length: > 0 } noCollide)
            sb.Append(",\n  \"noCollide\": ").Append(noCollide);
        if (c.TrackCount > 0)
            sb.Append(",\n  \"tracks\": ").Append(ConstructTracks.Json(c));
        sb.Append("\n}\n");
        return sb.ToString();
    }

    private static int[] Identity(int n)
    {
        var a = new int[n];
        for (var i = 0; i < n; i++)
            a[i] = i;
        return a;
    }

    /// <summary>Step <paramref name="k"/>'s links to earlier steps other than the one it goes on by, and what they all hold.</summary>
    private void AlsoLinks(StringBuilder sb, int k, int on, int socket, int own, HashSet<(int, int)> taken, Func<int, int> key, Func<int, string> refOf, ClipUses? plan)
    {
        var c = Body;
        var d = c.DefOf(k);
        var more = false;
        for (var e = c.FirstLink(k); e >= 0; e = c.NextLink(e))
        {
            int o = c.OtherEnd(e);
            if (key(o) >= key(k))
                continue;
            ref var l = ref c.Links[e >> 1];
            var (st, sd) = (e & 1) != 0 ? ((int)l.SA, (int)l.SB) : (l.SB, l.SA);
            taken.Add((o, st));
            taken.Add((k, sd)); // (and its own end: the build marks both ends used)
            var td = c.DefOf(o);
            if (o == on && st == socket && sd == own || st >= c.SocketCount(o) || sd >= d.Sockets.Length)
                continue; // (the step's own; a link to a merged receiver's centre socket is named "merged ...": ConstructMerge.SocketName)
            sb.Append(more ? ", [" : ", \"also\": [[").Append(refOf(o)).Append(", ").Append(Quote(ConstructMerge.SocketName(c, o, st))).Append(", ").Append(Quote(d.Sockets[sd].Name)).Append(']');
            more = true;
        }
        if (more)
            sb.Append(']');
    }

    private bool StepOn(int k, HashSet<(int, int)> taken, out int on, out int socket, out int own, out int spin, ref string why, Func<int, int> key)
    {
        on = socket = own = spin = -1;
        var c = Body;
        // The earliest step it hangs on by a link.
        for (var e = c.FirstLink(k); e >= 0; e = c.NextLink(e))
        {
            int o = c.OtherEnd(e);
            if (key(o) >= key(k) || !Hangs(c, o, k) || on >= 0 && key(o) > key(on))
                continue;
            ref var l = ref c.Links[e >> 1];
            var (st, sd) = (e & 1) != 0 ? (l.SA, l.SB) : (l.SB, l.SA); // (an entry on the B side: the other end is A)
            if (taken.Contains((o, st)))
                continue; // (an earlier step holds that socket: the build would refuse a second part on it)
            on = o;
            socket = st;
            own = sd;
        }
        if (on < 0)
            return false;
        var td = c.DefOf(on);
        var d = c.DefOf(k);
        if (socket >= c.SocketCount(on) || own >= d.Sockets.Length)
        {
            why = "a merged receiver's gun parts can't go in a blueprint here";
            return false;
        }
        if (d.HasJoint && own == d.LeafIndex)
            return false; // (the format fits a joint part by its base: this one goes on as a weld)
        c.SocketAt(on, socket, out _, out var dir);
        Span<byte> turns = stackalloc byte[4];
        var n = ConstructBuild.SpinTurns(d.Sockets[own].Dir, dir, turns);
        for (var s = 0; s < n; s++)
            if (turns[s] == c.Parts[k].Rot)
            {
                spin = s;
                return true;
            }
        return false; // (no socket turn gives it: a weld step keeps it where it is)
    }

    /// <summary>The freeform weld that put part <paramref name="k"/> on, from an earlier step, or -1.</summary>
    private int WeldOf(int k, Func<int, int> key)
    {
        var c = Body;
        for (var j = 0; j < c.JointCount; j++)
            if (c.Joints[j].Freeform && c.Joints[j].Child == k && key(c.Joints[j].Hinge) < key(k))
                return j;
        return -1;
    }

    internal static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
            sb.Append(ch is '"' or '\\' ? "\\" + ch : ch < 32 ? "\\u" + ((int)ch).ToString("x4", CultureInfo.InvariantCulture) : ch.ToString());
        return sb.Append('"').ToString();
    }
}
