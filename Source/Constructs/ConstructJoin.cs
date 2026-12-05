using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Joining two constructs into one (free placement, board item dev-sandbox-new-construct-nc01): a part welded so it
/// touches another construct lets the welder join them (<see cref="ConstructPlace.FindJoin"/> finds where). Every part of
/// the other construct moves into this one's frame (it is square to it, so each part only takes another Rot24 turn), with
/// its links, joints, wires and fuel and charge; a coupling between the two goes, a wire between them becomes one of its own.
/// </summary>
public sealed partial class ConstructWorld
{
    /// <summary>Why <paramref name="b"/> can't be merged into <paramref name="a"/>, or null.</summary>
    public string? CanMerge(Construct a, Construct b)
    {
        if (a == b)
            return "that's the same construct";
        if (a.PartCount + b.PartCount > Construct.MaxParts)
            return $"together they'd have more than {Construct.MaxParts} parts";
        if (a.JointCount + b.JointCount > Construct.MaxJoints)
            return $"together they'd have more than {Construct.MaxJoints} joints";
        if (a.RouteCount + b.RouteCount > Construct.MaxRoutes || a.RouteNodeCount + b.RouteNodeCount > Construct.MaxRouteNodes)
            return $"together they'd have more than {Construct.MaxRoutes} links";
        if (a.LinkCount + b.LinkCount + 8 > Construct.MaxLinks)
            return "together they'd have too many joins";
        if (a.Driver != 255 || b.Driver != 255)
            return "someone is driving it";
        for (var i = 0; i < b.PartCount; i++)
            if (b.Parts[i].SitterPlus1 != 0)
                return "someone is sitting in it";
        return null;
    }

    /// <summary>Merges the construct of <paramref name="plan"/> into <paramref name="a"/> (call <see cref="CanMerge"/> first). The other construct goes.</summary>
    public bool Merge(Construct a, in JoinPlan plan) => Merge(a, plan, exact: false);

    /// <summary>
    /// A sub-blueprint's body fitted at its use's place (the Building Station's big fit, SubBlueprints.JoinAt): merged by the plan's
    /// turn and place, no link made by the plan or by sockets meeting; the blueprint's own joining links follow.
    /// </summary>
    public bool MergeAt(Construct a, in JoinPlan plan) => Merge(a, plan, exact: true);

    private bool Merge(Construct a, in JoinPlan plan, bool exact)
    {
        var b = plan.Other;
        if (CanMerge(a, b) != null)
            return false;
        if (a.Dirty)
            a.Rebuild();
        if (b.Dirty)
            b.Rebuild();
        // Couplings between the two go (one body can't tow itself); wires between them become its own (below).
        for (var k = CouplingCount - 1; k >= 0; k--)
            if (Couplings[k].BodyA == a.Id && Couplings[k].BodyB == b.Id || Couplings[k].BodyA == b.Id && Couplings[k].BodyB == a.Id)
                Decouple(k, "the two were joined into one");
        var off = (ushort)a.PartCount;
        var joints = (byte)a.JointCount;
        a.ReserveParts(a.PartCount + b.PartCount);
        a.ReserveLinks(a.LinkCount + b.LinkCount + 8);
        a.ReserveJoints(a.JointCount + b.JointCount);
        var turn = plan.Turn;
        var momentum = a.Vel * a.Mass + b.Vel * b.Mass;
        var mass = a.Mass + b.Mass;
        for (var j = 0; j < b.JointCount; j++)
        {
            var jt = b.Joints[j];
            // A joint placed in b's body frame turns into a's; one placed in a freeform weld's frame (FrameOf) keeps its numbers,
            // since that frame moves with the weld's own pose. A weld on b's body frame takes the turn in its pose.
            var inBody = b.FrameOf(jt.ParentSeg) == 0;
            jt.Hinge = (ushort)(jt.Hinge + off);
            if (jt.Freeform)
            {
                jt.Child = (ushort)(jt.Child + off); // (its welded-on part: a's index now, or a client refuses the body's Full)
                if (inBody)
                {
                    jt.FixPos = plan.Offset + Rot24.Apply(turn, jt.FixPos);
                    jt.FixRot = Quaternion.Normalize(Rot24.Quat(turn) * jt.FixRot);
                }
            }
            else if (inBody)
            {
                jt.Pivot = plan.Offset + Rot24.Apply(turn, jt.Pivot);
                jt.Axis = Rot24.Apply(turn, jt.Axis);
            }
            jt.ParentSeg = jt.ParentSeg == 0 ? plan.Seg : (byte)(jt.ParentSeg + joints);
            a.Joints[a.JointCount++] = jt;
        }
        for (var i = 0; i < b.PartCount; i++)
        {
            var p = b.Parts[i];
            if (b.FrameOf(p.Seg) == 0) // (a part on a freeform weld's segment sits in that weld's frame, which moved with it above)
            {
                p.Pos = Quantise(plan.Offset + Rot24.Apply(turn, p.Pos));
                p.Rot = Rot24.Compose(turn, p.Rot);
            }
            p.Seg = p.Seg == 0 ? plan.Seg : (byte)(p.Seg + joints);
            a.Parts[a.PartCount++] = p;
            b.Parts[i].Store = 0; // (physical storage: the store moves with its part; b's removal mustn't free it)
        }
        for (var l = 0; l < b.LinkCount; l++)
        {
            var link = b.Links[l];
            link.A = (ushort)(link.A + off);
            link.B = (ushort)(link.B + off);
            a.Links[a.LinkCount++] = link;
        }
        a.LinksChanged();
        ConstructRoutes.Merge(a, b, off, plan.Offset, turn); // (routed links: nodes moved into a's frame with the parts)
        ConstructTracks.Merge(a, b, off);
        for (var k = XWireCount - 1; k >= 0; k--)
        {
            ref var x = ref XWires[k];
            var ab = x.BodyFrom == a.Id && x.BodyTo == b.Id;
            var ba = x.BodyFrom == b.Id && x.BodyTo == a.Id;
            if (!ab && !ba)
                continue;
            var from = ab ? x.From : x.From + off;
            var to = ab ? x.To + off : x.To;
            if (from < a.PartCount && to < a.PartCount)
                ConstructRoutes.Add(this, a, RouteType.Data, from, 255, CRoute.NoParent, 0, default, default, to, 255); // (a wire between the two becomes a straight data link)
            XWires[k] = XWires[--XWireCount];
            LinksDirty = true;
        }
        SubBlueprints.MergeTable(a, b, off, b.PartCount, turn, plan.Offset, true); // (its sub-blueprint uses come along, turned into a's frame)
        if (!exact)
        {
            AddLink(a, plan.PartA, plan.SockA, plan.PartB + off, plan.SockB);
            if (b.PartCount >= Construct.TreeMinParts)
                AutoLinkMany(a, off, a.PartCount); // (a big group: through the part tree, so joining stays linear)
            else
                for (var i = off; i < a.PartCount; i++)
                    ConstructBuild.AutoLink(this, a, i); // (every other socket the two meet at welds too)
        }
        a.AddFuel(b.Fuel);
        a.Charge += b.Charge;
        a.Cap += b.Cap; // (its capacitors too: the rebuild clamps it to what the joined banks hold)
        a.Pinned |= b.Pinned;
        a.Damaged |= b.Damaged;
        ConstructPlans.Merge(a, b, plan.Offset, turn, plan.Seg, joints); // (a part-built body's missing parts come along in a's frame)
        a.Wreck = false;
        Remove(b);
        a.Dirty = true;
        if (!exact)
            a.Rebuild(); // (an exact merge's caller lays its joining links first, then rebuilds once: SubBlueprints.JoinAt, the station's weld)
        a.Vel = mass > 0 ? momentum / mass : a.Vel;
        a.Wake();
        StructureDirty.Add(a.Id);
        Events.Add($"construct {b.Id} joined into construct {a.Id} ({a.PartCount} parts)");
        return true;
    }
}
