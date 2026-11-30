using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The game's one look for every ImGui screen (Sean, 2026-11-30: "Slate and Amber" with the "Industrial" fonts, picked on the
/// UI looks page; analysis in the project's second-opinion pack 4). Dark slate windows, amber for actions and what is on,
/// cyan only for what is selected and for the HUD's glass, 2 px corners. The colours are named here once and set into
/// ImGui's style before <see cref="_baseStyle"/> is copied, so <see cref="ApplyScale"/> keeps them and nothing is pushed
/// per frame. Screens that draw by hand (the HUD plates, the inventory's tiles) take the same names.
/// <para>
/// Fonts (Fonts/, SIL Open Font License, see Fonts/README.md): IBM Plex Sans Medium is the default text, Barlow Condensed
/// SemiBold the titles and big buttons (<see cref="FontHead"/>), IBM Plex Mono Medium numbers that line up
/// (<see cref="FontMono"/>). ImGui 1.92 bakes glyphs at the size drawn, so one file serves every size. A missing file is
/// logged and that role falls back to ImGui's built-in font: the game still runs.
/// </para>
/// </summary>
public sealed partial class Ui
{
    // ---- The palette (unscaled, linear 0-1 as ImGui takes them) ----
    internal static readonly float4 ThWindow = Hex(0x12181E), ThWell = Hex(0x0D1217), ThSurface = Hex(0x1B242D), ThSurfaceHot = Hex(0x25323F),
        ThSurfaceOn = Hex(0x2E3E4E), ThLine = Hex(0x2E3E4E, 0.85f), ThText = Hex(0xE8EFF5), ThDim = Hex(0x8E9EA9), ThDisabled = Hex(0x5C6D7A),
        ThAmber = Hex(0xF2992E), ThAmberHot = Hex(0xFFAE42), ThAmberInk = Hex(0x0B1117), ThCyan = Hex(0x4DD4F5), ThCyanFill = Hex(0x1A3B52),
        ThCyanDim = Hex(0x2B708A), ThGlass = Hex(0x0B1117, 0.84f), ThGood = Hex(0x4FD17A), ThWarn = Hex(0xF5B83D), ThBad = Hex(0xE85042),
        ThBadFill = Hex(0x592222), ThBadFillHot = Hex(0x782C2B);

    /// <summary>Titles, headers and the big menu buttons (Barlow Condensed SemiBold); null: the default font.</summary>
    public static ImFontPtr FontHead;

    /// <summary>Numbers in columns and readouts (IBM Plex Mono Medium); null: the default font.</summary>
    public static ImFontPtr FontMono;

    /// <summary>The default text size before the UI scale (ImGui's own font was 13; Plex Sans reads the same at 14).</summary>
    private const float ThTextSize = 14f;

    private static float4 Hex(uint rgb, float a = 1f) => new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, a);

    /// <summary>Loads the three fonts into the atlas: once, before the first frame (Init and InitHeadless).</summary>
    private static void LoadFonts(ImGuiIOPtr io)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fonts");
        var text = AddFont(io, dir, "IBMPlexSans-Medium.ttf");
        FontHead = AddFont(io, dir, "BarlowCondensed-SemiBold.ttf");
        FontMono = AddFont(io, dir, "IBMPlexMono-Medium.ttf");
        if (!text.IsNull())
            io.FontDefault = text;
    }

    private static ImFontPtr AddFont(ImGuiIOPtr io, string dir, string file)
    {
        var path = Path.Combine(dir, file);
        if (!File.Exists(path))
        {
            Console.WriteLine($"[ui] font {path} is missing: that text falls back to ImGui's built-in font");
            return default;
        }
        var bytes = System.Text.Encoding.UTF8.GetBytes(path + "\0");
        var font = io.Fonts.AddFontFromFileTTF(new ImString(bytes), ThTextSize, default, default);
        if (font.IsNull())
            Console.WriteLine($"[ui] font {path} could not be read: that text falls back to ImGui's built-in font");
        return font;
    }

    /// <summary>The theme's sizes and colours into the style (before <see cref="_baseStyle"/> is copied from it).</summary>
    private static unsafe void ApplyTheme(ImGuiStylePtr style)
    {
        style.FontSizeBase = ThTextSize;
        style.WindowRounding = 2f;
        style.ChildRounding = 2f;
        style.FrameRounding = 2f;
        style.PopupRounding = 2f;
        style.ScrollbarRounding = 2f;
        style.GrabRounding = 2f;
        style.TabRounding = 2f;
        style.WindowBorderSize = 1f;
        style.ChildBorderSize = 1f;
        style.PopupBorderSize = 1f;
        style.FrameBorderSize = 1f; // (buttons, boxes and radios get an edge: they read as things to press)
        style.TabBorderSize = 0f;
        style.TabBarBorderSize = 1f;
        style.TabBarOverlineSize = 2f;
        style.WindowPadding = new float2(12, 10);
        style.FramePadding = new float2(8, 5);
        style.CellPadding = new float2(6, 4);
        style.ItemSpacing = new float2(8, 6);
        style.ItemInnerSpacing = new float2(6, 4);
        style.IndentSpacing = 16f;
        style.ScrollbarSize = 12f;
        style.GrabMinSize = 6f; // (a slim grab leaves a slider's value readable)
        style.WindowTitleAlign = new float2(0f, 0.5f);
        style.ButtonTextAlign = new float2(0.5f, 0.5f);

        ref var c = ref style.Ptr->Colors; // (the style's own array: the property hands back a copy)
        c[(int)ImGuiCol.Text] = ThText;
        c[(int)ImGuiCol.TextDisabled] = ThDisabled;
        c[(int)ImGuiCol.WindowBg] = ThWindow;
        c[(int)ImGuiCol.ChildBg] = new float4(0, 0, 0, 0);
        c[(int)ImGuiCol.PopupBg] = ThAmberInk with { W = 0.98f }; // (darker than the tiles under a tooltip)
        c[(int)ImGuiCol.Border] = ThLine;
        c[(int)ImGuiCol.BorderShadow] = new float4(0, 0, 0, 0);
        c[(int)ImGuiCol.FrameBg] = ThWell;
        c[(int)ImGuiCol.FrameBgHovered] = ThSurface;
        c[(int)ImGuiCol.FrameBgActive] = ThSurfaceHot;
        c[(int)ImGuiCol.TitleBg] = ThWell;
        c[(int)ImGuiCol.TitleBgActive] = ThSurface;
        c[(int)ImGuiCol.TitleBgCollapsed] = ThWell;
        c[(int)ImGuiCol.MenuBarBg] = ThSurface;
        c[(int)ImGuiCol.ScrollbarBg] = ThWell with { W = 0.6f };
        c[(int)ImGuiCol.ScrollbarGrab] = ThSurfaceHot;
        c[(int)ImGuiCol.ScrollbarGrabHovered] = ThSurfaceOn;
        c[(int)ImGuiCol.ScrollbarGrabActive] = ThCyanDim;
        c[(int)ImGuiCol.CheckMark] = ThAmber;
        c[(int)ImGuiCol.SliderGrab] = ThAmber;
        c[(int)ImGuiCol.SliderGrabActive] = ThAmberHot;
        c[(int)ImGuiCol.Button] = ThSurfaceHot;
        c[(int)ImGuiCol.ButtonHovered] = Hex(0x34495C);
        c[(int)ImGuiCol.ButtonActive] = ThCyanFill;
        c[(int)ImGuiCol.Header] = ThCyanFill with { W = 0.75f };
        c[(int)ImGuiCol.HeaderHovered] = ThSurfaceHot;
        c[(int)ImGuiCol.HeaderActive] = ThCyanFill;
        c[(int)ImGuiCol.Separator] = ThLine;
        c[(int)ImGuiCol.SeparatorHovered] = ThCyanDim;
        c[(int)ImGuiCol.SeparatorActive] = ThCyan;
        c[(int)ImGuiCol.ResizeGrip] = ThSurfaceHot with { W = 0.5f };
        c[(int)ImGuiCol.ResizeGripHovered] = ThCyanDim;
        c[(int)ImGuiCol.ResizeGripActive] = ThCyan;
        c[(int)ImGuiCol.Tab] = ThSurface;
        c[(int)ImGuiCol.TabHovered] = ThSurfaceHot;
        c[(int)ImGuiCol.TabSelected] = ThSurfaceOn; // (the amber overline says which: amber is "on" everywhere)
        c[(int)ImGuiCol.TabSelectedOverline] = ThAmber;
        c[(int)ImGuiCol.TabDimmed] = ThSurface;
        c[(int)ImGuiCol.TabDimmedSelected] = ThSurfaceOn with { W = 0.8f };
        c[(int)ImGuiCol.TabDimmedSelectedOverline] = ThAmber with { W = 0.6f };
        c[(int)ImGuiCol.PlotLines] = ThCyan;
        c[(int)ImGuiCol.PlotLinesHovered] = ThAmber;
        c[(int)ImGuiCol.PlotHistogram] = ThAmber;
        c[(int)ImGuiCol.PlotHistogramHovered] = ThAmberHot;
        c[(int)ImGuiCol.TableHeaderBg] = ThSurface;
        c[(int)ImGuiCol.TableBorderStrong] = ThLine;
        c[(int)ImGuiCol.TableBorderLight] = ThLine with { W = 0.5f };
        c[(int)ImGuiCol.TableRowBg] = new float4(0, 0, 0, 0);
        c[(int)ImGuiCol.TableRowBgAlt] = new float4(1, 1, 1, 0.025f);
        c[(int)ImGuiCol.TextSelectedBg] = ThCyanFill;
        c[(int)ImGuiCol.DragDropTarget] = ThAmber;
        c[(int)ImGuiCol.NavCursor] = ThCyan;
        c[(int)ImGuiCol.ModalWindowDimBg] = new float4(0, 0, 0, 0.55f);
    }

    /// <summary>Hairline borders stay 1 or 2 px at any scale (ScaleAllSizes thins them under 1 px at small scales and thickens them past 2).</summary>
    private static void ClampBorders(ImGuiStylePtr style, float scale)
    {
        var px = Math.Clamp(MathF.Round(scale), 1f, 2f);
        style.WindowBorderSize = px;
        style.ChildBorderSize = px;
        style.PopupBorderSize = px;
        style.TabBarBorderSize = px;
    }

    /// <summary>The top centre hint plate's least width before the UI scale (what you look at, Sandbox's mode HUD lines).</summary>
    internal const float HudStripWidth = 420f;

    private static ImColor8 Col8(float4 c) => new((byte)(c.X * 255f + 0.5f), (byte)(c.Y * 255f + 0.5f), (byte)(c.Z * 255f + 0.5f), (byte)(c.W * 255f + 0.5f));

    /// <summary>
    /// A HUD glass plate (the Vitals panel's look): dark glass, a faint cyan edge and a cyan line along the top. Drawn on the
    /// background draw list, so it sits under every ImGui window (an open panel covers it) and under the text drawn over it.
    /// </summary>
    internal static void GlassPlate(float2 min, float2 max, float s)
    {
        var dl = ImGui.GetBackgroundDrawList();
        dl.AddRectFilled(min, max, Col8(ThGlass), 2f * s);
        dl.AddRect(min, max, Col8(ThCyanDim with { W = 0.55f }), 2f * s, ImDrawFlags.None, MathF.Max(1f, MathF.Round(s)));
        dl.AddRectFilled(min, new float2(max.X, min.Y + MathF.Max(2f, MathF.Round(2f * s))), Col8(ThCyan with { W = 0.85f }), 2f * s, ImDrawFlags.RoundCornersTop);
    }

    /// <summary>A glass plate behind the current window's content when it drew any (call before ImGui.End).</summary>
    private void GlassBehindWindow(float startY)
    {
        if (ImGui.GetCursorPosY() <= startY + 1f)
            return; // (nothing drawn: no empty plate)
        var p = ImGui.GetWindowPos();
        GlassPlate(p, p + ImGui.GetWindowSize(), _scale);
    }

    /// <summary>
    /// A row of joined buttons, one of them on (amber, dark text): a choice of one from a few (the Inventory's size filter,
    /// the game speed). Returns the index clicked this frame, or -1.
    /// </summary>
    internal int Segmented(string[] labels, int on)
    {
        var hit = -1;
        for (var i = 0; i < labels.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine(0, 1 * _scale);
            var sel = i == on;
            if (sel)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, ThAmber);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThAmberHot);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThAmber);
                ImGui.PushStyleColor(ImGuiCol.Text, ThAmberInk);
            }
            else
                ImGui.PushStyleColor(ImGuiCol.Button, ThSurface);
            if (ImGui.Button(labels[i]))
                hit = i;
            ImGui.PopStyleColor(sel ? 4 : 1);
        }
        return hit;
    }

    /// <summary>The width <see cref="Segmented"/> takes for these labels (each label's text to its "##").</summary>
    internal float SegmentedWidth(string[] labels)
    {
        var w = 0f;
        var pad = ImGui.GetStyle().FramePadding.X * 2;
        foreach (var l in labels)
            w += ImGui.CalcTextSize(l, true).X + pad;
        return w + (labels.Length - 1) * _scale;
    }

    /// <summary>A button in the theme's amber (the screen's main action), with dark text.</summary>
    internal static bool PrimaryButton(ImString label, float2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThAmberHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.Text, ThAmberInk);
        var hit = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return hit;
    }

    /// <summary>A button that leaves or ends something (dark red fill, red edge).</summary>
    internal static bool DangerButton(ImString label, float2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThBadFillHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.Border, ThBad);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        var hit = ImGui.Button(label, size);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
        return hit;
    }
}
