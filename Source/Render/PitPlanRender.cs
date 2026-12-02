using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Pit plans on screen while the ground drill is out (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"; PitPlans.cs): each plan's rim at its top,
/// its design floor (a pit's every bench, a ramp's slope) and the corners between, drawn through the ground so the floor shows under what is
/// still to dig. Amber while guarded, grey-blue when not, brighter for the plan under the crosshair. The Survey mode's ghost is the plan being
/// staked (green, or red with the reason it can't be), the Bench mode's the strip the next cut takes. Nothing allocates.
/// </summary>
public static class PitPlanRender
{
    /// <summary>Set by the drill's frame (Program.SandboxPitPlans.cs): the plans show while it is out.</summary>
    public static bool Show;

    /// <summary>The plan under the crosshair (its id; 0: none).</summary>
    public static ushort Aimed;

    /// <summary>The survey's ghost: the plan as it would be staked now.</summary>
    public static bool GhostOn, GhostOk;
    public static PitPlan Ghost;

    /// <summary>The survey's first edge before a pad's or a pit's width is staked.</summary>
    public static bool EdgeOn;
    public static Vector3 EdgeA, EdgeB;

    /// <summary>The Bench mode's next strip (a bench cut).</summary>
    public static bool StripOn;
    public static DigOp Strip;

    private const int MaxLevelsDrawn = 24;

    private static readonly Vector3 Guarded = new(0.95f, 0.72f, 0.25f), Open = new(0.5f, 0.62f, 0.78f), GhostGood = new(0.4f, 1f, 0.5f), GhostBad = new(1f, 0.3f, 0.25f), StripColour = new(0.35f, 0.9f, 1f);

    public static void Draw(Renderer gfx, ConstructWorld world)
    {
        if (!Show)
            return;
        gfx.SetDepthTest(false);
        var set = world.PitPlans;
        for (var k = 0; k < set.Count; k++)
        {
            ref readonly var p = ref set.Plans[k];
            var c = p.Guard ? Guarded : Open;
            DrawPlan(gfx, in p, p.Id == Aimed ? Vector3.Min(c * 1.3f, Vector3.One) : c, p.Id == Aimed ? 0.85f : 0.55f);
        }
        if (GhostOn)
            DrawPlan(gfx, in Ghost, GhostOk ? GhostGood : GhostBad, 0.8f);
        if (EdgeOn)
        {
            RouteRender.Line(gfx, EdgeA, EdgeB, GhostGood, 0.8f, 0.04f);
            Post(gfx, EdgeA, 1.2f, GhostGood);
            Post(gfx, EdgeB, 1.2f, GhostGood);
        }
        if (StripOn)
            DrawStrip(gfx, in Strip);
        gfx.SetDepthTest(true);
    }

    private static void DrawPlan(Renderer gfx, in PitPlan p, Vector3 colour, float opacity)
    {
        var (l, w) = (p.Length, p.Width);
        switch (p.Shape)
        {
            case PitShape.Ramp:
                // Its two edges down the slope, its ends, and the ground's level at the top end.
                Edge(gfx, p, 0, 0, p.Floor, l, 0, p.FloorEnd, colour, opacity, 0.035f);
                Edge(gfx, p, 0, w, p.Floor, l, w, p.FloorEnd, colour, opacity, 0.035f);
                Edge(gfx, p, 0, 0, p.Floor, 0, w, p.Floor, colour, opacity, 0.035f);
                Edge(gfx, p, l, 0, p.FloorEnd, l, w, p.FloorEnd, colour, opacity, 0.035f);
                Edge(gfx, p, l * 0.5f, 0, (p.Floor + p.FloorEnd) * 0.5f, l * 0.5f, w, (p.Floor + p.FloorEnd) * 0.5f, colour, opacity * 0.6f, 0.02f);
                break;
            case PitShape.Pit:
            {
                Rect(gfx, p, 0, p.Top, colour, opacity, 0.04f);
                var levels = Math.Min(p.Levels, MaxLevelsDrawn);
                for (var k = 0; k < levels; k++)
                {
                    var inset = k * p.BenchWidth;
                    if (2 * inset >= l || 2 * inset >= w)
                        break;
                    var above = k == 0 ? p.Top : p.Top - p.BenchHeight * k;
                    var floor = MathF.Max(p.Floor, p.Top - p.BenchHeight * (k + 1));
                    Rect(gfx, p, inset, floor, colour, opacity * (k == levels - 1 ? 1f : 0.75f), k == levels - 1 ? 0.04f : 0.025f);
                    Risers(gfx, p, inset, above, floor, colour, opacity * 0.6f, 0.02f); // (the riser at each corner)
                }
                break;
            }
            default:
                Rect(gfx, p, 0, p.Top, colour, opacity, 0.04f);
                Rect(gfx, p, 0, p.Floor, colour, opacity, 0.04f);
                Risers(gfx, p, 0, p.Top, p.Floor, colour, opacity * 0.6f, 0.025f);
                break;
        }
        Post(gfx, p.Point(0, 0, p.Top), 1.5f, colour); // (the first stake)
    }

    private static void Risers(Renderer gfx, in PitPlan p, float inset, float top, float floor, Vector3 colour, float opacity, float radius)
    {
        for (var k = 0; k < 4; k++)
        {
            var x = (k & 1) == 0 ? inset : p.Length - inset;
            var z = (k & 2) == 0 ? inset : p.Width - inset;
            Edge(gfx, p, x, z, top, x, z, floor, colour, opacity, radius);
        }
    }

    private static void Rect(Renderer gfx, in PitPlan p, float inset, float h, Vector3 colour, float opacity, float radius)
    {
        var (x0, z0, x1, z1) = (inset, inset, p.Length - inset, p.Width - inset);
        Edge(gfx, p, x0, z0, h, x1, z0, h, colour, opacity, radius);
        Edge(gfx, p, x1, z0, h, x1, z1, h, colour, opacity, radius);
        Edge(gfx, p, x1, z1, h, x0, z1, h, colour, opacity, radius);
        Edge(gfx, p, x0, z1, h, x0, z0, h, colour, opacity, radius);
    }

    /// <summary>A line in the plan's frame from (x0, z0) at h0 to (x1, z1) at h1: in pieces on a planetoid, so it follows the curve.</summary>
    private static void Edge(Renderer gfx, in PitPlan p, float x0, float z0, float h0, float x1, float z1, float h1, Vector3 colour, float opacity, float radius)
    {
        var pieces = World.Map.Planetoid != null ? 4 : 1;
        var prev = p.Point(x0, z0, h0);
        for (var i = 1; i <= pieces; i++)
        {
            var t = i / (float)pieces;
            var next = p.Point(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t, h0 + (h1 - h0) * t);
            RouteRender.Line(gfx, prev, next, colour, opacity, radius);
            prev = next;
        }
    }

    private static void Post(Renderer gfx, Vector3 at, float height, Vector3 colour) =>
        RouteRender.Line(gfx, at, at + PitPlan.UpAt(at) * height, colour, 0.85f, 0.04f);

    /// <summary>A bench cut's box: its floor and top outlines and the corners.</summary>
    private static void DrawStrip(Renderer gfx, in DigOp op)
    {
        var up = PitPlan.UpAt(op.At);
        var floor = PitPlan.HeightOf(op.At);
        var top = PitPlan.HeightOf(op.To);
        var b = PitPlan.AtHeight(op.To, floor);
        var line = b - op.At;
        line -= up * Vector3.Dot(line, up);
        var dir = line.LengthSquared() > 1e-6f ? Vector3.Normalize(line) : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var side = Vector3.Normalize(Vector3.Cross(up, dir)) * op.Radius;
        var ends = dir * op.Radius;
        Span<Vector3> c = [op.At - ends - side, b + ends - side, b + ends + side, op.At - ends + side];
        for (var i = 0; i < 4; i++)
        {
            var a0 = c[i];
            var a1 = c[(i + 1) & 3];
            RouteRender.Line(gfx, PitPlan.AtHeight(a0, floor), PitPlan.AtHeight(a1, floor), StripColour, 0.85f, 0.03f);
            RouteRender.Line(gfx, PitPlan.AtHeight(a0, top), PitPlan.AtHeight(a1, top), StripColour, 0.5f, 0.02f);
            RouteRender.Line(gfx, PitPlan.AtHeight(a0, floor), PitPlan.AtHeight(a0, top), StripColour, 0.5f, 0.02f);
        }
    }
}
