namespace CallOfSlop;

/// <summary>
/// The Planner Console's big screen (panel source <c>planner</c>; the subassembly flow design's sheet 1b): the build's line on top, then
/// one tab at a time, picked with the keys along its bottom (Lines, Tree, Gaps, Jobs, Network: the console's hidden Tab setting, so every
/// peer shows the same tab) and scrolled with Up and Down (this PC's own view). It reads <see cref="PlannerConsoleRows"/>; the planner's
/// panel (the use key) shows the same tabs at a desk's size, with the Slice tab. Nothing here allocates once the console's view is made.
/// </summary>
public static class PlannerScreen
{
    public const int Tabs = 5; // Lines, Build tree, Gaps, Jobs, Network (the Tab setting's options)

    private static readonly string[] TabNames = ["LINES", "BUILD TREE", "GAPS", "JOBS", "NETWORK"];

    /// <summary>Server: a tab key on the screen (<c>planner.lines</c> and the rest): the console's Tab setting.</summary>
    public static string? Tab(Construct c, int part, int tab)
    {
        ref var p = ref c.Parts[part];
        if (!ConstructConfig.Has(p.D, CfgKey.LinePage))
            return "this console has no tabs";
        ConstructConfig.Put(ref p, p.D, CfgKey.LinePage, Math.Clamp(tab, 0, Tabs - 1));
        return null;
    }

    /// <summary>The console's tab, 0 to 4.</summary>
    public static int TabOf(in CPart p, ConstructPartDef d) => Math.Clamp((int)ConstructConfig.Get(p, d, CfgKey.LinePage, 0), 0, Tabs - 1);

    public static void Fill(ConstructWorld world, Construct c, int part, PanelDef panel, PanelCard card)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        LogicDisplays.Ink(p, d, card);
        if (!ConstructPower.On(c, part))
        {
            card.State = PanelState.Fault;
            card.Add(0, "No power");
            return;
        }
        var v = PlannerConsoleRows.Of(world, c, part, ConstructRender.Now);
        var tab = TabOf(p, d);
        var cols = card.Cols;
        var rows = card.TextRows;
        card.Add(0, "PLANNER  ").Add(0, TabNames[tab]);
        if (v.LinkedN == 0)
        {
            card.State = PanelState.Idle;
            int at = 0, column = 0;
            card.Wrap("Link its watch output to Line Consoles, Building Stations, Station Consoles and Bake Ovens: they join its network.", cols, 1, rows - 1, 0, ref at, ref column);
            return;
        }
        card.State = PanelState.Working;
        var line = 1;
        if (v.Steps > 0 && line < rows)
        {
            card.Add(line, v.Tree[0].Name).Add(line, "  ").Add(line, v.Fitted).Add(line, " of ").Add(line, v.Steps).Add(line, " fitted").Clip(line, cols);
            line++;
        }
        var room = Math.Max(1, rows - line);
        int first, shown;
        switch (tab)
        {
            case 0:
                Window(card, room, v.LineN, cols, out first, out shown);
                for (var k = first; k < first + shown; k++, line++)
                {
                    ref readonly var r = ref v.Lines[k];
                    card.Field(line, r.Name, Math.Min(18, cols / 3), false, 0).Add(line, ' ');
                    var from = card.Length(line);
                    card.Add(line, PlannerConsoleRows.Word(r.State)).Tint(line, from, card.Length(line), PlannerConsoleRows.Colour(r.State));
                    card.Add(line, "  ").Add(line, PlannerConsoleRows.RoleText(r)).Add(line, "  ").Add(line, r.Text).Clip(line, cols);
                }
                break;
            case 1:
                if (v.TreeN == 0)
                {
                    Say(card, line, rows, cols, "No build on this network. Send a design from the planner (the use key), or start a station.");
                    break;
                }
                Window(card, room, v.TreeN, cols, out first, out shown);
                for (var k = first; k < first + shown; k++, line++)
                {
                    ref readonly var t = ref v.Tree[k];
                    card.Indent(line, t.Depth * 2).Field(line, t.Name, Math.Max(8, cols / 2), false, 0).Add(line, ' ').Add(line, t.Done).Add(line, '/').Add(line, t.Total).Add(line, "  ").Add(line, t.Text).Clip(line, cols);
                }
                break;
            case 2:
                if (v.GapN == 0)
                {
                    Say(card, line, rows, cols, "No gaps. The works check lists here what this network can't make, with the choices, when a design is sent.");
                    break;
                }
                Window(card, room, v.GapN, cols, out first, out shown);
                for (var k = first; k < first + shown; k++, line++)
                {
                    ref readonly var g = ref v.Gaps[k];
                    card.Add(line, g.Node).Add(line, ": ").Add(line, g.Reason).Clip(line, cols);
                }
                break;
            case 3:
                if (v.JobN == 0)
                {
                    Say(card, line, rows, cols, "No machines on this network: link a Line Console, and wire its Run to its machines.");
                    break;
                }
                Window(card, room, v.JobN, cols, out first, out shown);
                for (var k = first; k < first + shown; k++, line++)
                {
                    ref readonly var j = ref v.Jobs[k];
                    ProductionLines.Look(j.State, out var colour, out _, out _);
                    card.Field(line, j.Name, Math.Min(18, cols / 3), false, 0).Add(line, ' ');
                    var from = card.Length(line);
                    card.Add(line, j.Word).Tint(line, from, card.Length(line), colour);
                    if (j.Count > 0)
                        card.Add(line, "  order ").Add(line, j.Made).Add(line, '/').Add(line, j.Count);
                    card.Clip(line, cols);
                }
                break;
            default:
                Window(card, room, v.NetN, cols, out first, out shown);
                for (var k = first; k < first + shown; k++, line++)
                {
                    ref readonly var n = ref v.Net[k];
                    card.Add(line, n.Linked ? "+ " : n.Through ? "  " : "! ").Field(line, n.Name, Math.Min(20, cols / 2), false, 0).Add(line, ' ').Add(line, n.Kind);
                    if (!n.Linked && !n.Through)
                        card.Add(line, "  not linked").Dim(line);
                    card.Clip(line, cols);
                }
                break;
        }
    }

    private static void Say(PanelCard card, int line, int rows, int cols, string text)
    {
        int at = 0, column = 0;
        card.Wrap(text, cols, line, rows - line, 0, ref at, ref column);
    }

    /// <summary>The rows of a list of <paramref name="n"/> that show in <paramref name="room"/>, by the viewer's scroll; the scroll mark on the title.</summary>
    private static void Window(PanelCard card, int room, int n, int cols, out int first, out int shown)
    {
        card.ScrollMax = Math.Max(0, n - room);
        first = card.Scroll = Math.Clamp(card.Scroll, 0, card.ScrollMax);
        shown = Math.Min(room, n - first);
        if (shown < n)
            card.ScrollMark(0, first, shown, n, cols);
        card.Clip(0, cols);
    }
}
