using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The Services map (phase B4 part 2; four-concepts neon/09 section 9.5), opened from a design's Engineer's panel (Program.SandboxServicesMap.cs):
/// the ship's service network side on and from above, its runs in gold and a cut run in pulsing red, its nooks, hatches and flap valves, and
/// the autonomous Service Shells as dots (grey docked, gold out, white at work). A line says who runs them, or that nobody is free; a button
/// sets their rounds on or off (CActKind.NetworkRounds). Drawn on the window's draw list; its text is made only when what it says changes.
/// </summary>
public sealed partial class Ui
{
    public bool ServicesMapOpen { get; private set; }
    public ushort ServicesMapBody { get; private set; }
    public bool ServicesMapLinkAsked; // LINK pressed (the program sends it after the drawing: Program.SandboxServicesMap.cs)

    private string _smLine = "", _smCuts = "";
    private (string? Op, int Cuts, int Out, int Count) _smKey = (null, -1, -1, -1);

    public void OpenServicesMap(ushort body) => (ServicesMapBody, ServicesMapOpen, _smKey) = (body, true, (null, -1, -1, -1));

    public void CloseServicesMap() => ServicesMapOpen = false;

    private static readonly Vector3 SmGold = new(0.95f, 0.75f, 0.25f), SmRed = new(1f, 0.25f, 0.2f), SmGrey = new(0.55f, 0.55f, 0.55f), SmTeal = new(0.35f, 0.85f, 0.8f);

    /// <summary>The map (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawServicesMap(Game game, Construct c, double now)
    {
        if (!ServicesMapOpen)
            return false;
        if (c.NetState is not { } S)
        {
            CloseServicesMap();
            return false;
        }
        var open = true;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.5f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(760 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(560 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.96f);
        if (ImGui.Begin("Services map###servicesmap"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            var outCount = 0;
            for (var i = 0; i < S.DotCount; i++)
                if (S.Dots[i].Task != NetShellTask.Docked)
                    outCount++;
            var key = (S.Operator, S.Cuts, outCount, S.DotCount);
            if (key != _smKey)
            {
                _smKey = key;
                _smLine = S.DotCount == 0 ? "NO SERVICE SHELLS: the ship has no nook"
                    : S.Operator != null ? $"OPERATOR: {S.Operator}. {S.DotCount} shell{(S.DotCount == 1 ? "" : "s")}, {outCount} out"
                    : $"NO FREE CREW - SHELLS DOCKED ({S.DotCount} in their pods)";
                _smCuts = S.Cuts == 0 ? "No cut runs" : $"{S.Cuts} cut run{(S.Cuts == 1 ? "" : "s")}: {S.LoadsOff} port{(S.LoadsOff == 1 ? "" : "s")} or hatch{(S.LoadsOff == 1 ? "" : "es")} without power or data";
            }
            ImGui.Text(_smLine);
            ImGui.Text(_smCuts);
            if (S.DotCount > 0)
            {
                ImGui.SameLine();
                if (ImGui.Button(S.AutoRounds ? "AUTO ROUNDS [ON]"u8 : "AUTO ROUNDS [OFF]"u8))
                    game.SandboxSend(CActKind.NetworkRounds, body: c.Id, part: (ushort)(S.AutoRounds ? 0 : 1));
                ImGui.SameLine();
                if (ImGui.Button("LINK TO A SHELL"u8))
                    ServicesMapLinkAsked = true;
            }
            ImGui.TextDisabled("Side on (bow right), then from above. Gold: runs. Red: cut. Squares: nooks. Bars: flap valves. Dots: shells (grey docked, teal driven)."u8);
            var avail = ImGui.GetContentRegionAvail();
            var origin = ImGui.GetCursorScreenPos();
            var half = MathF.Max(60, (avail.Y - 8) * 0.5f);
            DrawServicesPane(S, origin, new float2(avail.X, half), side: true, now);
            DrawServicesPane(S, new float2(origin.X, origin.Y + half + 8), new float2(avail.X, half), side: false, now);
            ImGui.Dummy(new float2(avail.X, half * 2 + 8));
        }
        ImGui.End();
        if (!open)
            CloseServicesMap();
        return ServicesMapOpen;
    }

    /// <summary>One view of the network into the box at <paramref name="at"/>: side on (Z along, Y up) or from above (Z along, X across).</summary>
    private static void DrawServicesPane(ShipNetworkState S, float2 at, float2 size, bool side, double now)
    {
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(at, new float2(at.X + size.X, at.Y + size.Y), Hud.Colour(new Vector3(0.05f, 0.06f, 0.08f), 0.9f));
        var net = S.N;
        if (net.Nodes.Count == 0)
            return;
        float minA = float.MaxValue, maxA = float.MinValue, minB = float.MaxValue, maxB = float.MinValue;
        foreach (var n in net.Nodes)
        {
            var (a, b) = ((float)n.Z, side ? (float)n.Y : (float)n.X);
            (minA, maxA, minB, maxB) = (MathF.Min(minA, a), MathF.Max(maxA, a), MathF.Min(minB, b), MathF.Max(maxB, b));
        }
        const float pad = 12;
        var scale = MathF.Min((size.X - 2 * pad) / MathF.Max(1, maxA - minA), (size.Y - 2 * pad) / MathF.Max(1, maxB - minB));
        var cx = at.X + size.X * 0.5f;
        var cy = at.Y + size.Y * 0.5f;
        var (midA, midB) = ((minA + maxA) * 0.5f, (minB + maxB) * 0.5f);
        float2 P(double x, double y, double z) => new(cx - ((float)z - midA) * scale, cy - ((side ? (float)y : (float)x) - midB) * scale); // (bow to the right: the ship's -Z)
        var pulse = 0.55f + 0.45f * MathF.Sin((float)now * 6f);
        for (var k = 0; k < net.Edges.Count; k++)
        {
            var e = net.Edges[k];
            var (na, nb) = (net.Nodes[e.A], net.Nodes[e.B]);
            var cut = S.EdgeCut[k] != 0;
            dl.AddLine(P(na.X, na.Y, na.Z), P(nb.X, nb.Y, nb.Z), cut ? Hud.Colour(SmRed, pulse) : Hud.Colour(SmGold, e.Class == NetEdgeClass.KeelCrawlway ? 0.95f : 0.55f), cut ? 3f : 1.5f);
        }
        foreach (var n in net.Nodes)
        {
            var p = P(n.X, n.Y, n.Z);
            if (n.Kind == NetNodeKind.Nook)
                dl.AddRectFilled(new float2(p.X - 4, p.Y - 4), new float2(p.X + 4, p.Y + 4), Hud.Colour(SmGold, 0.95f));
            else if (n.Kind == NetNodeKind.FlapValve)
                dl.AddRectFilled(new float2(p.X - 1, p.Y - 4), new float2(p.X + 1, p.Y + 4), Hud.Colour(SmTeal, 0.9f));
            else if (n.Kind == NetNodeKind.Hatch)
                dl.AddRectFilled(new float2(p.X - 2, p.Y - 2), new float2(p.X + 2, p.Y + 2), Hud.Colour(SmGold, 0.6f));
        }
        for (var i = 0; i < S.DotCount; i++)
        {
            ref var d = ref S.Dots[i];
            var a = net.Nodes[d.Node];
            float2 p;
            if (d.Edge != NetShells.None && d.Next < net.Nodes.Count)
            {
                var b = net.Nodes[d.Next];
                var t = d.T;
                p = P(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
            }
            else
                p = P(a.X, a.Y, a.Z);
            var col = d.Task switch
            {
                NetShellTask.Docked => Hud.Colour(SmGrey, 0.9f),
                NetShellTask.Linked => Hud.Colour(SmTeal, 1f),
                NetShellTask.Splicing or NetShellTask.Servicing => Hud.Colour(Vector3.One, pulse),
                _ => Hud.Colour(SmGold, 1f),
            };
            ImDrawListExtensions.AddCircleFilled(dl, in p, d.Task == NetShellTask.Docked ? 3f : 5f, col, 12);
        }
    }
}
