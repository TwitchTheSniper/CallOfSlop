using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// Plan view's Service layer (the shell service network, ShipDesigner/DesignNetwork*.cs): the deck's runs drawn in service gold at the
/// plan's cut (a crawlway or a rail strong, a duct plain, a gallery dashed, a spur faint, a single-path feed red), its flap valves as a bar
/// across the run, nooks, hatches and ports as squares and risers as rings; the network's stats and findings in the left panel, with
/// four tools that click on the deck (add a nook, move a riser, a gallery to a crawlway, a rail on a kind of run). The page's Service
/// layer is the same (tools/ship-designer/wwwroot/index.html, drawService). Both read the scene's "service" block only.
/// </summary>
public sealed partial class Ui
{
    private bool _planService;
    private string _svcTool = ""; // "", "nook", "riser", "crawlway", "rail"
    private double? _svcRiserFrom; // the riser being moved: where it was (along the deck)

    private const uint SvcGold = 0xf2c94c, SvcInk = 0x1b2229, SvcRed = 0xff5a44;

    /// <summary>--sd-do's service: the layer on or off, as its checkbox.</summary>
    public void ShipDesignerTestService(bool on) => SetPlanService(on);

    /// <summary>The layer turned on or off: the model sends the "service" block from now on, or stops.</summary>
    private void SetPlanService(bool on)
    {
        _planService = on;
        _svcTool = "";
        _svcRiserFrom = null;
        ViewCmd();
        Rebuild();
    }

    /// <summary>The Service layer's lines and marks at the plan's cut (over everything, as the metre grid is).</summary>
    private void DrawPlanService()
    {
        if (!_planService || !Has(S, "plan") || !Has(S, "service"))
            return;
        var p = Get(S, "plan");
        var sv = Get(S, "service");
        var fl = D(p, "floor");
        var cut = D(p, "cut");
        Vector3 P(double[] w) => Stacked ? new Vector3((float)w[0], (float)w[1], (float)(fl - cut + 0.02)) : new Vector3((float)w[0], (float)(fl + cut - 0.02), (float)w[2]);
        var right = Vector3.UnitX;
        var along = Stacked ? Vector3.UnitY : Vector3.UnitZ;
        GB strong = new() { Lines = true }, plain = new() { Lines = true }, faint = new() { Lines = true }, red = new() { Lines = true }, ink = new() { Lines = true };
        foreach (var e in Arr(sv, "edges"))
        {
            Vector3 a = P(Nums(Get(e, "a"))), b = P(Nums(Get(e, "b")));
            var cls = Str(e, "cls");
            var gb = B(e, "warn") ? red : cls == "spur" ? faint : B(e, "crawl") || B(e, "rail") ? strong : plain;
            if (cls == "riser")
            {
                Ring(gb, a, 0.25f);
                continue;
            }
            if (Vector3.Distance(a, b) < 1e-3f)
                continue;
            if (cls == "gallery" && !B(e, "crawl"))
            {
                // dashed 7-5 (at 10 cm a step: 0.7 m on, 0.5 m off)
                var len = Vector3.Distance(a, b);
                for (var s = 0f; s < len; s += 1.2f)
                    gb.Seg(Vector3.Lerp(a, b, s / len), Vector3.Lerp(a, b, MathF.Min(len, s + 0.7f) / len));
            }
            else if (gb == strong)
            {
                // three lines side by side: the wide run
                var n = Vector3.Normalize(Vector3.Cross(b - a, Stacked ? Vector3.UnitZ : Vector3.UnitY)) * 0.05f;
                gb.Seg(a, b);
                gb.Seg(a + n, b + n);
                gb.Seg(a - n, b - n);
            }
            else
                gb.Seg(a, b);
        }
        foreach (var n in Arr(sv, "nodes"))
        {
            var at = P(Nums(Get(n, "at")));
            switch (Str(n, "kind"))
            {
                case "flap":
                    ink.Seg(at - right * 0.3f, at + right * 0.3f);
                    ink.Seg(at - right * 0.3f + along * 0.03f, at + right * 0.3f + along * 0.03f);
                    break;
                case "nook":
                    Square(strong, at, 0.35f);
                    Square(ink, at, 0.4f);
                    break;
                case "hatch":
                    Square(strong, at, 0.15f);
                    Square(ink, at, 0.19f);
                    break;
                case "port":
                    Square(plain, at, 0.12f);
                    break;
            }
        }
        var order = 9;
        Add(faint, new Mat(SvcGold, Alpha: 0.45f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: order));
        Add(plain, new Mat(SvcGold, Alpha: 0.9f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: order));
        Add(strong, new Mat(SvcGold, Alpha: 1f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: order));
        Add(red, new Mat(SvcRed, Alpha: 1f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: order));
        Add(ink, new Mat(SvcInk, Alpha: 1f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: order + 1));

        void Ring(GB g, Vector3 c, float r)
        {
            for (var i = 0; i < 12; i++)
            {
                float a0 = i * MathF.Tau / 12, a1 = (i + 1) * MathF.Tau / 12;
                g.Seg(c + right * (r * MathF.Cos(a0)) + along * (r * MathF.Sin(a0)), c + right * (r * MathF.Cos(a1)) + along * (r * MathF.Sin(a1)));
            }
            g.Seg(c - right * r, c + right * r); // (a rung across)
        }
        void Square(GB g, Vector3 c, float h)
        {
            Vector3 x = right * h, z = along * h;
            g.Seg(c - x - z, c + x - z);
            g.Seg(c + x - z, c + x + z);
            g.Seg(c + x + z, c - x + z);
            g.Seg(c - x + z, c - x - z);
        }
    }

    /// <summary>A click on the deck with a Service tool armed: the tool's command at that point. True when the click was the tool's.</summary>
    private bool ServiceClick(float2 m)
    {
        if (_svcTool.Length == 0 || !Plan || !Has(S, "plan") || PlanFloorPoint(m) is not { } at)
            return false;
        var deck = I(Get(S, "plan"), "deck");
        var along = Stacked ? at.Y : at.Z;
        JsonObject op;
        switch (_svcTool)
        {
            case "riser" when _svcRiserFrom is null:
            {
                // First click: the riser to move (the nearest ring within 1.5 m).
                double best = 1.5;
                foreach (var e in Arr(Get(S, "service"), "edges"))
                    if (Str(e, "cls") == "riser" && Nums(Get(e, "a")) is var a && Math.Sqrt(Math.Pow(a[0] - at.X, 2) + Math.Pow((Stacked ? a[1] : a[2]) - along, 2)) is var dd && dd < best)
                        (best, _svcRiserFrom) = (dd, Stacked ? a[1] : a[2]);
                _sdTip = _svcRiserFrom is null ? "No riser there: click on a riser's ring to move it." : "Click where the riser goes (it runs through every deck).";
                return true;
            }
            case "riser":
                op = new JsonObject { ["op"] = "netRiser", ["deck"] = deck, ["x"] = at.X, ["y"] = at.Y, ["z"] = at.Z, ["fromZ"] = _svcRiserFrom };
                _svcRiserFrom = null;
                break;
            default:
                op = new JsonObject { ["op"] = _svcTool switch { "nook" => "netNook", "crawlway" => "netCrawlway", _ => "netRail" }, ["deck"] = deck, ["x"] = at.X, ["y"] = at.Y, ["z"] = at.Z };
                break;
        }
        var a2 = Cmd(op);
        if (Str(a2, "error") is { Length: > 0 } err)
            Toast(err);
        _sdTip = ModeTip;
        _svcTool = "";
        return true;
    }

    /// <summary>The Service layer's panel: the four stats, the tools and what the network's checks found.</summary>
    private void ServicePanel()
    {
        if (!_planService || !Has(S, "service"))
            return;
        var sv = Get(S, "service");
        var st = Get(sv, "stats");
        H2("Service network");
        ImGuiSafe.TextWrapped($"{D(st, "lengthM"):0} m, hatches {I(st, "hatchesReached")}/{I(st, "hatchesTotal")}");
        ImGuiSafe.TextWrapped($"Longest trip {D(st, "longestTripS"):0} s, round {D(st, "roundTimeS"):0} s");
        ImGuiSafe.TextWrapped($"{I(st, "nodes")} nodes, {I(st, "edges")} edges (128 at most)");
        foreach (var (tool, text) in new[] { ("nook", "Add nook"), ("riser", "Move riser"), ("crawlway", "Toggle crawlway"), ("rail", "Toggle rail") })
        {
            var on = _svcTool == tool;
            if (on)
                ImGui.PushStyleColor(ImGuiCol.Button, new float4(0.55f, 0.42f, 0.1f, 1f));
            if (ImGui.Button($"{text}##sdsvc{tool}"))
            {
                _svcTool = on ? "" : tool;
                _svcRiserFrom = null;
                _sdTip = _svcTool switch
                {
                    "nook" => "Click on a run to put a nook there (on the player's own nook: takes it out).",
                    "riser" => "Click on a riser's ring, then where it goes.",
                    "crawlway" => "Click on a side gallery: a crawlway (0.9 x 0.8 m) where there is room, or a duct again.",
                    "rail" => "Click on a run: a rail on every run of its kind, or none.",
                    _ => ModeTip,
                };
            }
            if (on)
                ImGui.PopStyleColor();
            if (tool != "riser" && tool != "rail")
                ImGui.SameLine();
        }
        Label("Autonomous shells carried");
        Num("svcshells", D(st, "shells"), v => Cmd(new JsonObject { ["op"] = "netShells", ["n"] = (int)Math.Round(v) }), 1);
        var issues = Arr(sv, "issues").ToList();
        if (issues.Count == 0)
            Hint("Every hatch is reached from a nook.");
        foreach (var i in issues.Take(8))
            ImGuiSafe.TextColoredWrapped(Str(i, "level") == "error" ? new float4(1f, 0.42f, 0.31f, 1f) : new float4(1f, 0.69f, 0.18f, 1f), Str(i, "text"));
        if (issues.Count > 8)
            Hint($"... and {issues.Count - 8} more");
        Hint("Gold: the network shells walk (crawlways and rails strong, ducts plain, galleries dashed, spurs faint, a single-path feed red). Bars are flap valves, squares nooks, hatches and ports, rings risers.");
    }
}
