using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// One designer the main menu's DESIGNER hub lists (Sean, 2026-12-04: "a page that lists all the different designers with an icon
/// showing what the designer makes", and hop between them). A designer adds itself with one entry in <see cref="Ui.Designers"/>: its
/// name, what it makes, an icon drawn from boxes, and how the main menu opens, closes and tells it is open. A designer that only works
/// at a desk in the world leaves <see cref="Open"/> null and says where in <see cref="Where"/>: the hub lists it, greyed.
/// </summary>
public sealed class DesignerEntry
{
    /// <summary>A short key, unique among the designers (the switcher's choice).</summary>
    public required string Id;
    /// <summary>Its name as the hub shows it ("Ship Designer").</summary>
    public required string Name;
    /// <summary>One line on what it makes, under the name.</summary>
    public required string Makes;
    /// <summary>The icon: drawn in a square of half-size r round c, in col (DesignerIcons has the box helpers).</summary>
    public required Action<ImDrawListPtr, float2, float, ImColor8> Icon;
    /// <summary>Opens it from the main menu; null: not from the menu (see <see cref="Where"/>).</summary>
    public Action<Ui>? Open;
    /// <summary>Is it open now (drawn by Program's main-menu branch)?</summary>
    public Func<Ui, bool> IsOpen = _ => false;
    /// <summary>Shuts it, keeping its design as it is (the next open shows it again).</summary>
    public Action<Ui> Close = _ => { };
    /// <summary>Where it is found when it can't open from the menu ("At a Panel Designer desk in a world").</summary>
    public string Where = "";
}

/// <summary>Icon helpers for <see cref="DesignerEntry.Icon"/>: boxes, triangles and circles in a unit square (-1..1 each way).</summary>
public static class DesignerIcons
{
    public static void Box(ImDrawListPtr dl, float2 c, float r, ImColor8 col, float x0, float y0, float x1, float y1, float round = 0.05f) =>
        ImDrawListExtensions.AddRectFilled(dl, new float2(c.X + x0 * r, c.Y + y0 * r), new float2(c.X + x1 * r, c.Y + y1 * r), col, round * r, ImDrawFlags.None);

    public static void Tri(ImDrawListPtr dl, float2 c, float r, ImColor8 col, float ax, float ay, float bx, float by, float cx, float cy)
    {
        var a = new float2(c.X + ax * r, c.Y + ay * r);
        var b = new float2(c.X + bx * r, c.Y + by * r);
        var d = new float2(c.X + cx * r, c.Y + cy * r);
        ImDrawListExtensions.AddTriangleFilled(dl, in a, in b, in d, col);
    }

    public static void Dot(ImDrawListPtr dl, float2 c, float r, ImColor8 col, float x, float y, float radius) =>
        dl.AddCircleFilled(new float2(c.X + x * r, c.Y + y * r), radius * r, col, 20);

    public static void Line(ImDrawListPtr dl, float2 c, float r, ImColor8 col, float x0, float y0, float x1, float y1, float width)
    {
        var a = new float2(c.X + x0 * r, c.Y + y0 * r);
        var b = new float2(c.X + x1 * r, c.Y + y1 * r);
        ImDrawListExtensions.AddLine(dl, in a, in b, col, width * r);
    }

    /// <summary>A ship side on: hull, superstructure, bridge and an engine at the stern.</summary>
    public static void Ship(ImDrawListPtr dl, float2 c, float r, ImColor8 col)
    {
        Tri(dl, c, r, col, -0.85f, 0.05f, 0.95f, 0.05f, 0.7f, 0.45f);
        Tri(dl, c, r, col, -0.85f, 0.05f, 0.7f, 0.45f, -0.7f, 0.45f);
        Box(dl, c, r, col, -0.55f, -0.25f, 0.25f, 0.08f);
        Box(dl, c, r, col, -0.4f, -0.5f, -0.05f, -0.2f);
        Box(dl, c, r, col, -1f, 0.1f, -0.82f, 0.38f);
        Line(dl, c, r, col, 0.05f, -0.25f, 0.05f, -0.7f, 0.06f);
    }

    /// <summary>A truck side on: its body, a cab with a window, two wheels with hubs.</summary>
    public static void Vehicle(ImDrawListPtr dl, float2 c, float r, ImColor8 col, ImColor8 cut)
    {
        Box(dl, c, r, col, -0.95f, -0.1f, 0.95f, 0.35f);
        Box(dl, c, r, col, 0.2f, -0.55f, 0.85f, -0.05f, 0.12f);
        Box(dl, c, r, cut, 0.4f, -0.45f, 0.75f, -0.2f, 0);
        foreach (var x in (ReadOnlySpan<float>)[-0.55f, 0.55f])
        {
            Dot(dl, c, r, col, x, 0.45f, 0.3f);
            Dot(dl, c, r, cut, x, 0.45f, 0.1f);
        }
    }

    /// <summary>A turret: its ring, the gunhouse and a long barrel.</summary>
    public static void Turret(ImDrawListPtr dl, float2 c, float r, ImColor8 col)
    {
        Box(dl, c, r, col, -0.75f, 0.4f, 0.75f, 0.62f);
        Box(dl, c, r, col, -0.55f, -0.15f, 0.4f, 0.4f, 0.25f);
        Box(dl, c, r, col, 0.25f, -0.06f, 1f, 0.1f);
        Box(dl, c, r, col, 0.85f, -0.12f, 1f, 0.16f);
        Box(dl, c, r, col, -0.3f, -0.32f, 0.05f, -0.1f);
    }

    /// <summary>A reactor stack upright: domes at each end, a banded vessel, steam pipes off its side.</summary>
    public static void Reactor(ImDrawListPtr dl, float2 c, float r, ImColor8 col, ImColor8 cut)
    {
        Box(dl, c, r, col, -0.38f, -0.7f, 0.38f, 0.7f, 0.12f);
        Dot(dl, c, r, col, 0, -0.68f, 0.3f);
        Dot(dl, c, r, col, 0, 0.68f, 0.3f);
        foreach (var y in (ReadOnlySpan<float>)[-0.35f, 0f, 0.35f])
            Box(dl, c, r, cut, -0.38f, y - 0.03f, 0.38f, y + 0.03f, 0);
        Box(dl, c, r, col, 0.38f, -0.32f, 0.85f, -0.2f, 0);
        Box(dl, c, r, col, 0.73f, -0.32f, 0.85f, 0.6f, 0);
        Box(dl, c, r, col, -0.85f, 0.2f, -0.38f, 0.32f, 0);
    }

    /// <summary>A Brutalist block: a heavy mass under a thrown roof slab, a slot window, a dark doorway.</summary>
    public static void Building(ImDrawListPtr dl, float2 c, float r, ImColor8 col, ImColor8 cut)
    {
        Box(dl, c, r, col, -0.95f, -0.62f, 0.95f, -0.45f, 0);
        Box(dl, c, r, col, -0.8f, -0.45f, 0.8f, 0.75f, 0);
        Box(dl, c, r, col, -0.95f, 0.68f, 0.95f, 0.8f, 0);
        Box(dl, c, r, cut, -0.2f, 0.15f, 0.2f, 0.68f, 0);
        Box(dl, c, r, cut, -0.6f, -0.25f, 0.45f, -0.12f, 0);
    }

    /// <summary>A formed hull panel: a slanted plate with its ribs.</summary>
    public static void Panel(ImDrawListPtr dl, float2 c, float r, ImColor8 col, ImColor8 cut)
    {
        Tri(dl, c, r, col, -0.8f, -0.55f, 0.6f, -0.75f, 0.8f, 0.55f);
        Tri(dl, c, r, col, -0.8f, -0.55f, 0.8f, 0.55f, -0.6f, 0.75f);
        Line(dl, c, r, cut, -0.33f, -0.62f, -0.13f, 0.68f, 0.05f);
        Line(dl, c, r, cut, 0.13f, -0.68f, 0.33f, 0.62f, 0.05f);
        Line(dl, c, r, cut, -0.7f, 0.1f, 0.7f, -0.1f, 0.05f);
    }
}

public sealed partial class Ui
{
    private static readonly ImColor8 DzCut = new(18, 24, 30, 255);

    /// <summary>
    /// Every designer in the game, in the hub's order. A new designer adds one entry here (and, if it opens from the menu, draws itself
    /// in Program's main-menu branch beside the others and calls <see cref="DesignerSwitcher"/> in its bar). Kept as a list so a later
    /// change can show them as tabs or pop-outs of one screen (Sean, 2026-12-02) from the same entries.
    /// </summary>
    public static readonly List<DesignerEntry> Designers =
    [
        new()
        {
            Id = "ship", Name = "Ship Designer", Makes = "Whole ships: the hull, its pieces, rooms and fittings.",
            Icon = DesignerIcons.Ship,
            Open = ui => ui.OpenShipDesigner(), IsOpen = ui => ui.ShipOnlyDesignerOpen, Close = ui => ui.ForceCloseShipDesigner(),
        },
        new()
        {
            Id = "vehicle", Name = "Vehicle Designer", Makes = "Ground vehicles: cars, trucks, tanks and mining rigs on wheels or tracks.",
            Icon = (dl, c, r, col) => DesignerIcons.Vehicle(dl, c, r, col, DzCut),
            Open = ui => ui.OpenVehicleDesigner(), IsOpen = ui => ui.VehicleDesignerOpen, Close = ui => ui.ForceCloseShipDesigner(),
        },
        new()
        {
            Id = "weapon", Name = "Weapon Designer", Makes = "Turrets and weapon modules for a socket, built from gun pieces.",
            Icon = DesignerIcons.Turret,
            Open = ui => ui.OpenWeaponDesigner(), IsOpen = ui => ui.WeaponDesignerOpen, Close = ui => ui.CloseWeaponDesigner(),
        },
        new()
        {
            Id = "reactor", Name = "Reactor Designer", Makes = "Reactor stacks from the modular kit, joined by steam pipes.",
            Icon = (dl, c, r, col) => DesignerIcons.Reactor(dl, c, r, col, DzCut),
            Open = ui => ui.OpenReactorDesigner(null, false, null), IsOpen = ui => ui.ReactorDesignerOpen, Close = ui => ui.CloseReactorDesigner(),
        },
        new()
        {
            Id = "building", Name = "Building Designer", Makes = "Buildings drawn room by room, with solid walls up to 3 m thick.",
            Icon = (dl, c, r, col) => DesignerIcons.Building(dl, c, r, col, DzCut),
            Open = ui => ui.OpenBuildingDesigner(), IsOpen = ui => ui.BuildingDesignerOpen, Close = ui => ui.CloseBuildingDesigner(),
        },
        new()
        {
            Id = "panel", Name = "Panel Designer", Makes = "Formed hull panels, ordered from a Panel Former.",
            Icon = (dl, c, r, col) => DesignerIcons.Panel(dl, c, r, col, DzCut),
            Where = "At a Panel Designer desk in a world: its orders go to the linked formers.",
        },
    ];

    /// <summary>A hub card's width in layout pixels; two to a row.</summary>
    private const float DesignerCardWidth = 330;

    /// <summary>Set by Program each frame: true on the main menu (no session), where the designers open from the hub and can be switched.</summary>
    public bool MainMenu;

    private string? _dzSwitch; // a switch asked for this frame ("" = back to the hub), done after the drawing by ApplyDesignerSwitch

    /// <summary>Main menu > DESIGNER: the hub page (Lobby.cs draws its panel; closing any designer opened from here comes back to it).</summary>
    private void DrawDesignerHub()
    {
        ImGui.TextColored(ThDim, "Pick a designer. Each keeps its design while you hop to another."u8);
        ImGui.Spacing();
        var cardW = DesignerCardWidth * _scale;
        var cardH = 92 * _scale;
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < Designers.Count; i++)
        {
            var e = Designers[i];
            if (i % 2 == 1)
                ImGui.SameLine();
            var can = e.Open != null;
            var p0 = ImGui.GetCursorScreenPos();
            ImGui.BeginGroup(); // (the card is one item, so the next sits beside it or under it)
            ImGui.PushID(i);
            var hit = ImGui.InvisibleButton("##dzcard"u8, new float2(cardW, cardH)) && can;
            var hover = ImGui.IsItemHovered();
            ImGui.PopID();
            var p1 = p0 + new float2(cardW, cardH);
            dl.AddRectFilled(p0, p1, ImGui.GetColorU32(hover && can ? ThSurfaceHot : ThSurface), 2 * _scale);
            dl.AddRect(p0, p1, ImGui.GetColorU32(hover && can ? ThAmber : ThLine), 2 * _scale);
            var iconR = 30 * _scale;
            var iconC = p0 + new float2(14 * _scale + iconR, cardH * 0.5f);
            dl.AddRectFilled(iconC - new float2(iconR + 6 * _scale), iconC + new float2(iconR + 6 * _scale), ImGui.GetColorU32(ThWell), 2 * _scale);
            e.Icon(dl, iconC, iconR, can ? new ImColor8(242, 153, 46, 255) : new ImColor8(92, 109, 122, 255));
            var tx = iconC.X + iconR + 18 * _scale;
            var wrap = p1.X - 10 * _scale;
            ImGui.SetCursorScreenPos(new float2(tx, p0.Y + 10 * _scale));
            ImGui.PushFont(FontHead, 22);
            ImGuiSafe.TextColored(can ? ThText : ThDisabled, e.Name.ToUpperInvariant());
            ImGui.PopFont();
            ImGui.SetCursorScreenPos(new float2(tx, ImGui.GetCursorScreenPos().Y));
            ImGui.PushTextWrapPos(wrap - ImGui.GetWindowPos().X);
            ImGuiSafe.TextColoredWrapped(ThDim, can ? e.Makes : e.Where);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(p0);
            ImGui.Dummy(new float2(cardW, cardH));
            ImGui.EndGroup();
            if (hover && !can)
                ImGuiSafe.SetTooltip(e.Makes);
            if (hit)
                _dzSwitch = e.Id;
        }
        ImGui.Spacing();
    }

    /// <summary>
    /// The hop between designers, drawn in a designer's bar on the main menu only (nothing over a match, where a designer belongs to its
    /// console): a "Designers" drop-down with the hub and every other designer that opens from the menu. It only notes the pick.
    /// </summary>
    public void DesignerSwitcher(string selfId)
    {
        if (!MainMenu)
            return;
        ImGui.SetNextItemWidth(DesignerSwitcherWidth);
        if (ImGui.BeginCombo("##dzswitch"u8, "Designers"u8))
        {
            if (ImGui.Selectable("All designers"u8))
                _dzSwitch = "";
            ImGui.Separator();
            foreach (var e in Designers)
            {
                if (e.Open == null)
                    continue;
                if (ImGui.Selectable(e.Name, e.Id == selfId) && e.Id != selfId)
                    _dzSwitch = e.Id;
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hop to another designer; this one keeps its design."u8);
    }

    /// <summary>The switcher's width (a bar that measures its right-hand group adds it).</summary>
    public float DesignerSwitcherWidth => 130 * _scale;

    /// <summary>Program, after the main menu's drawing: does the hop the hub or a switcher asked for.</summary>
    public void ApplyDesignerSwitch()
    {
        if (_dzSwitch is not { } to)
            return;
        _dzSwitch = null;
        _page = Page.Designers; // (shutting the designer comes back to the hub)
        var target = Designers.Find(e => e.Id == to && e.Open != null);
        foreach (var e in Designers)
            if (e != target && e.IsOpen(this))
                e.Close(this);
        if (target != null && !target.IsOpen(this))
            target.Open!(this);
    }

    /// <summary>Is any designer that the hub opens open now?</summary>
    public bool AnyMenuDesignerOpen => Designers.Exists(e => e.Open != null && e.IsOpen(this));
}
