using System.Numerics;

namespace CallOfSlop;

// The Works Planner's shared shapes (design: the subassembly flow redesign, 2026-11-30; contract: the project's
// subassembly-flow/CONTRACT.md). Step 1 builds the tree and checks it against a works headless (--plan-check); nothing in play reads
// these yet.

/// <summary>A build tree node's level: the ship, a module built off the main station, a kit baked into one part, a made part, an extruded piece.</summary>
public enum NodeKind : byte { Ship, Module, Kit, Part, Piece }

/// <summary>A planner job's state (step 2 on): planned, released to a machine, being made, made, landed on its booked slot, fitted; or stuck with a reason.</summary>
public enum JobState : byte { Planned, Released, Making, Made, Landed, Fitted, Stuck }

/// <summary>
/// What a line is for, as the planner reads it (values as the Planner Console's LineRole setting, PlannerSettings.cs, which owns the
/// setting; Auto: the planner suggests one from what the line ends in).
/// </summary>
public enum LineKind : byte { Auto, FinalAssembly, Module, Kit, Hull, SmallParts, Extraction }

/// <summary>What kind of machine makes a node (the works check finds the machines of that kind that take its order).</summary>
public enum MakerKind : byte { None, Extruder, GrowFormer, PanelFormer, LaserCutter, Press, BakeOven, Assembler, Station }

/// <summary>
/// One node of a <see cref="BuildTree"/>. Its children are contiguous (<see cref="FirstChild"/>, <see cref="ChildCount"/>): what it is made
/// from. <see cref="Count"/> of it are needed by its parent (a kit's 6 identical angles are one node of count 6).
/// </summary>
public struct TreeNode
{
    public NodeKind Kind;
    public string Name;
    public int Parent, FirstChild, ChildCount;
    public int Count;
    public int NeedRank; // lower is sooner: the main station's fit rank of the step it serves (a child carries its parent's)
    public MakerKind Maker;
    public float Seconds; // a rough estimate of one, on its maker (step 1: constants, PlanTimes)
    public float MassKg;
    public Vector3 Size; // metres
    public int Step; // the blueprint step it is (a ship's own part or a module's), else -1
    public WorkOrder Order; // the order its maker takes for one (Count 1); default for the ship and modules
    public ushort Def; // its part def id (a run-time def's id this session), or ConstructParts.None
}

/// <summary>A ship as the planner sees it: every node from the ship down to the extruded pieces, each with what makes it and when it is needed.</summary>
public sealed class BuildTree
{
    public string Name = "";
    public TreeNode[] Nodes = [];
    public int Root;
    public int Steps; // blueprint steps
    public readonly List<string> Notes = new(); // what the maker couldn't place (a part with no known maker...)

    public ReadOnlySpan<TreeNode> ChildrenOf(int n) => Nodes.AsSpan(Nodes[n].FirstChild, Nodes[n].ChildCount);

    /// <summary>How many of node <paramref name="n"/> the whole ship needs (its count times every parent's).</summary>
    public int Total(int n)
    {
        var t = 1;
        for (var k = n; k >= 0; k = Nodes[k].Parent)
            t *= Math.Max(1, Nodes[k].Count);
        return t;
    }
}

/// <summary>Rough times for step 1's estimate (step 2 measures them on the machines). Seconds.</summary>
public static class PlanTimes
{
    public const float ExtrudeMps = 0.2f; // a line Extruder's speed (measured 2026-11-29, Works II)
    public const float PieceSetup = 5f;
    public const float PressStroke = 8f;
    public const float Form = 30f;
    public const float Cut = 20f;
    public const float Bake = 60f;
    public const float LayPiece = 12f; // a kit station's rover laying one piece on the bed
    public const float Assemble = 30f;
    public const float FitStep = 15f; // a rover trip at the main station
}
