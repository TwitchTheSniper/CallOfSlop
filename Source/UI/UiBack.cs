using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The one Back button (Sean, 2026-12-06: "unify the back button to always be in the top left, so navigation is consistent"; then
/// "it should be in the top left of every UI window"). Every menu page and every designer puts it first in its window, at the
/// window's top-left, in the A2 look (UiTheme.cs): the full-screen designers in their top bar with <see cref="BackButton"/>, the
/// menu panels with <see cref="PanelBack"/>, which adds Esc where the page has no other use for it.
/// </summary>
public sealed partial class Ui
{
    /// <summary>Where a full-screen window's Back goes: its top-left corner, as the designers' bars start (10, 9 px in).</summary>
    internal float2 BackSpot => ImGui.GetMainViewport().WorkPos + new float2(10 * _scale, 9 * _scale);

    /// <summary>
    /// The Back button where the cursor is (a designer's bar draws it first, so it lands on <see cref="BackSpot"/>): "&lt; BACK" in
    /// the title face, a surface fill with the theme's edge. <paramref name="label"/> replaces the word for a page whose way back
    /// does more (LEAVE, CLOSE SERVER), <paramref name="danger"/> draws it red. True when clicked.
    /// </summary>
    internal bool BackButton(string? tip, ReadOnlySpan<byte> label = default, bool danger = false)
    {
        ImGui.PushFont(FontHead, 18);
        if (danger)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ThBadFill);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThBadFillHot);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThBadFill);
            ImGui.PushStyleColor(ImGuiCol.Border, ThBad);
        }
        var hit = ImGui.Button(label.IsEmpty ? "< BACK###uiback"u8 : label, new float2(0, 26 * _scale));
        if (danger)
            ImGui.PopStyleColor(4);
        ImGui.PopFont();
        if (tip != null && ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(tip);
        return hit;
    }

    /// <summary>
    /// The Back button of a menu page's window, drawn first, at the window's top-left (the page's title follows on its own row or
    /// beside it). <paramref name="esc"/>: Esc does it too (off where the page handles Esc itself, or uses it, as Settings does to
    /// cancel a key being bound). True when clicked or Esc'd; the caller acts on it after its drawing.
    /// </summary>
    internal bool PanelBack(string? tip, bool esc, ReadOnlySpan<byte> label = default, bool danger = false)
    {
        var hit = BackButton(tip, label, danger);
        if (esc && !hit && ImGui.IsKeyPressed(ImGuiKey.Escape, false) && !ImGui.GetIO().WantTextInput
            && !ImGui.IsPopupOpen(""u8, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
            hit = true;
        return hit;
    }

    /// <summary>
    /// A tool run's page (--sd-do "page NAME", to see each page's Back): every designer and screen shut, then the main menu's page
    /// (main, single, multi, settings, designers), screen (music, appearance, maps: the Single player page's map select) or a
    /// designer by its hub id (ship, vehicle, weapon, reactor) opened as its button opens it.
    /// </summary>
    public void TestMenuPage(string name, Settings s, Audio audio)
    {
        foreach (var e in Designers)
            if (e.IsOpen(this))
                e.Close(this);
        if (AppearanceOpen)
            CloseAppearance();
        _msOpen = false;
        _page = Page.Main;
        switch (name)
        {
            case "main": break;
            case "single": _page = Page.SinglePlayer; break;
            case "multi": _page = Page.Multiplayer; break;
            case "settings": _page = Page.Settings; break;
            case "designers": _page = Page.Designers; break;
            case "music": OpenMusicPlayer(audio); break;
            case "appearance": OpenAppearance(); break;
            case "maps":
                _page = Page.SinglePlayer;
                OpenMapSelect(s);
                break;
            default:
                _page = Page.Designers;
                if (Designers.Find(e => e.Id == name && e.Open != null) is { } d)
                    d.Open!(this);
                else
                    Console.WriteLine($"[ui] tool run: no page or designer \"{name}\"");
                break;
        }
    }
}
