using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the tipping skip (brief V, the starter flatbed: "a small electric flatbed whose bed is a tipping ore skip"; DesignVehicles.Skip).
/// Its piece is the bed frame (bearers and hinge knuckles, solid boxes); on it, as the boarding ramp's leaves are (DesignParts.Systems.cs
/// RampLeaves): a motor hinge along the skip's pour side (".j0", hidden), the game's <see cref="DesignVehicles.SkipPart"/> itself on that hinge's
/// segment (a real part: its bulk store, its scoop's pour past 55 degrees and its looks are the part's own), and a tip lever at its front end
/// (".car", leaf 1 of the drawing). F on the lever tips the skip to <see cref="DesignVehicles.SkipTip"/> degrees, so it pours over its hinge side,
/// and F again sets it down (<see cref="LiftUse"/>: one stop, as a ramp has). The hinge moves as any joint, so the pose, the wire and a save
/// carry it.
/// </summary>
public static partial class DesignParts
{
    /// <summary>The hinge's push (N m): a skip full of iron ore (about 5.9 t, 107 kN m about the hinge as --part-built-check measures it) with half again to spare.</summary>
    public const float SkipStrength = 1.6e5f;

    /// <summary>Seconds a skip takes to tip, and to come down again.</summary>
    public const float SkipSeconds = 4f;

    private static bool IsSkipLift(string id) => id.StartsWith("liftskip", StringComparison.Ordinal);

    /// <summary>Whether a design part is a tipping skip's lever (F tips or sets down the skip).</summary>
    public static bool IsSkip(ConstructPartDef d) => ElementOf(d) is { Kind: "lift" } e && IsSkipLift(e.Id);

    /// <summary>A tipping skip piece's frame, hinge, skip and lever (see the class).</summary>
    private static void SkipLeaves(in PieceAt a, DesignMesh m)
    {
        var (p, e, els) = (a.P, a.E, a.Els);
        FrameBoxes(e, m);
        var lever = m.Leaves?.Find(l => l.Leaf == 1) is { } lv ? lv : default;
        if (ConstructParts.Find(DesignVehicles.SkipPart) is not { } skipDef)
        {
            Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}: the game has no \"{DesignVehicles.SkipPart}\" part; it is a bare frame");
            return;
        }
        var id = "liftskip" + e.Id.Replace('.', '_');
        var joints = 0;
        foreach (var x in els)
            if (x.Joint != null)
                joints++;
        // The skip's frame as the part stands it (AsReal: its +Y out of the deck, +Z along): it pours over its own -X edge, so the hinge runs
        // along that edge at the bearers' top, turned so that a positive angle lifts its +X side up and over.
        var up = Vector3.Normalize(a.Y);
        var side = Vector3.Normalize(Vector3.Cross(up, Vector3.Normalize(a.Z)));
        var foot = a.O + up * (float)DesignVehicles.SkipBearer;
        var skip = new Element { Id = $"{id}.skip", Kind = "piece", Name = DesignVehicles.SkipPart };
        if (!AsReal(skip, skipDef, DesignVehicles.SkipPart, up, a.Z, foot, p.Kind))
            return;
        if (joints + 1 > Construct.MaxJoints)
        {
            Console.WriteLine($"[design] the {p.Kind} {e.Id} doesn't tip: the body's {Construct.MaxJoints} joints are all used (it stands fixed)");
            els.Add(skip);
            Weld(els, a.At, els.Count - 1);
            return;
        }
        var hinge = foot - side * (float)DesignVehicles.SkipHx;
        var axis = NearestDir(a.Z);
        if (Vector3.Dot(Vector3.Cross(ConstructParts.DirVector(axis), side), up) < 0)
            axis ^= 1;
        var angle = (float)(DesignVehicles.SkipTip * Math.PI / 180);
        var ram = new Element
        {
            Id = $"{id}.j0", Kind = "lift", Name = "Tipping skip hinge", Kg = 25f, NoCollider = true, BoxMin = hinge - new Vector3(0.05f), BoxMax = hinge + new Vector3(0.05f),
            Joint = new JointSpec { Type = JointType.Motor, Axis = axis, Min = 0, Max = angle, Speed = angle / SkipSeconds, Strength = SkipStrength, Pivot = hinge },
        };
        els.Add(ram);
        Weld(els, a.At, els.Count - 1);
        skip.Seg = (byte)(joints + 1);
        els.Add(skip);
        Weld(els, els.Count - 2, els.Count - 1);
        if (lever.To > lever.From)
        {
            var l = Leaf($"{id}.car", "Skip tip lever", m, lever.From, lever.To, a.X, a.Y, a.Z);
            (l.Fn, l.Door, l.Kind) = ("", null, "lift");
            els.Add(l);
            Weld(els, a.At, els.Count - 1);
        }
        else
            Console.WriteLine($"[design] the {p.Kind} {e.Id} draws no tip lever: F can't tip it");
    }
}
