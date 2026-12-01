using System.Text.Json;
using Brutal.ImGuiApi;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's Catalogue part piece panel (Sean, 2026-12-01: extraction pieces, and pressed parts generally, placeable in the
/// designers): pick any part of the Tab inventory by category and name, or press one at a size (a die, its pattern, the blank's sides and
/// material, as a Press makes it: Pressed.KeyOf), or type any part key the game knows. The piece is built as that real part
/// (DesignParts.Catalogue.cs).
/// </summary>
public sealed partial class Ui
{
    private string _catGroup = "All";
    private ImInputString? _catFind;
    private List<(string Group, string Name)>? _catParts; // (the listed parts by inventory category, made once: the part table doesn't change in a run)
    private int _catDie, _catPattern = -1, _catW, _catH, _catL;
    private byte _catMat;

    private const int CatShown = 40; // names listed at once under a search

    /// <summary>A catalogue part piece's controls: what it is now, the inventory list, the pressed-size maker and a key box.</summary>
    private void CatalogueControls(JsonElement p, int pid)
    {
        H3("Part");
        var part = Str(p, "part");
        if (part.Length == 0)
            Note("No part picked yet: the piece is drawn as a marked crate and left out of the ship.");
        else if (B(p, "partKnown"))
        {
            var sz = p.TryGetProperty("partSize", out var s) && s.GetArrayLength() == 3 ? $"{s[0].GetDouble():0.##} x {s[1].GetDouble():0.##} x {s[2].GetDouble():0.##} m" : "";
            Note($"{Pressed.Label(part)}: {sz}, {D(p, "partKg"):0.#} kg. Built as this part, welded to the hull, turned square to the ship.");
        }
        else
            Note($"The game has no part \"{part}\": it is left out of the ship.");
        void Pick(string key) => Cmd(C("setPiece", ("id", pid), ("part", key)));

        // From the inventory: a category, then a search over its names.
        _catParts ??= [.. ConstructParts.All.Where(SandboxCatalogue.Listed).Select(d => (SandboxCatalogue.Classify(d).Group, d.Name)).OrderBy(x => x.Group, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal)];
        Label("From the inventory");
        var groups = new List<string> { "All" };
        groups.AddRange(_catParts.Select(x => x.Group).Distinct());
        MatCombo("catgroup" + pid, _catGroup, groups, v => _catGroup = v);
        _catFind ??= new ImInputString(48);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##sdcatfind"u8, "Search parts"u8, _catFind, ImGuiInputTextFlags.None);
        var find = ImGuiSafe.Text(_catFind).Trim();
        var shown = 0;
        if (ImGui.BeginChild("##sdcatlist"u8, new Brutal.Numerics.float2(0, 150 * _scale), ImGuiChildFlags.Borders, ImGuiWindowFlags.None))
        {
            foreach (var (g, name) in _catParts)
            {
                if (_catGroup != "All" && g != _catGroup || find.Length > 0 && !name.Contains(find, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (++shown > CatShown)
                {
                    Note("... more: narrow the search.");
                    break;
                }
                if (ImGui.Selectable(name + "##sdcat", name == part))
                    Pick(name);
            }
            if (shown == 0)
                Note("No part matches.");
        }
        ImGui.EndChild();

        PressedMaker(pid, Pick);

        Label("Or any part key");
        TextBox("catkey" + pid, part, v => Pick(v.Trim()), "a part's name or key", max: DesignCatalogue.MaxPart);
        Hint("Any part the game makes: a part's name, a pressed part's key (Pressed Part (...)), an extrusion's (Extrusion ...). The piece stands on the skin with its footprint's middle at the piece's point, turned to the nearest square turn; Turn and Recess move it, Size does not.");
    }

    /// <summary>A pressed part at a size: die, pattern, the blank's sides (5 cm steps, from the pattern's preset) and material; refused sizes say why.</summary>
    private void PressedMaker(int pid, Action<string> pick)
    {
        var t = PressTable.Current;
        if (t.Dies.Length == 0)
            return;
        Label("Pressed at a size");
        _catDie = Math.Clamp(_catDie, 0, t.Dies.Length - 1);
        var die = t.Dies[_catDie];
        MatCombo("catdie" + pid, die.Family, t.Dies.Select(d => d.Family), v =>
        {
            _catDie = Math.Max(0, Array.FindIndex(t.Dies, d => d.Family == v));
            _catPattern = -1;
        });
        die = t.Dies[_catDie];
        if (die.Patterns.Length == 0)
            return;
        if (_catPattern < 0 || _catPattern >= die.Patterns.Length)
        {
            _catPattern = 0;
            (_catW, _catH, _catL, _catMat) = (die.Patterns[0].Preset.W, die.Patterns[0].Preset.H, die.Patterns[0].Preset.L, die.Patterns[0].Preset.Material);
        }
        var pat = die.Patterns[_catPattern];
        MatCombo("catpat" + pid, pat.Label.Length > 0 ? pat.Label : pat.Id, die.Patterns.Select(q => q.Label.Length > 0 ? q.Label : q.Id), v =>
        {
            _catPattern = Math.Max(0, Array.FindIndex(die.Patterns, q => (q.Label.Length > 0 ? q.Label : q.Id) == v));
            var q = die.Patterns[_catPattern];
            (_catW, _catH, _catL, _catMat) = (q.Preset.W, q.Preset.H, q.Preset.L, q.Preset.Material);
        });
        pat = die.Patterns[_catPattern];
        var top = Math.Max(die.AcrossMax, Pressed.MinCm);
        var len = Math.Max(die.LengthMax, Pressed.MinCm);
        Slider("Width", _catW, Pressed.MinCm, top, Extrusion.StepCm, " cm", v => _catW = (int)v, "catw" + pid);
        Slider("Height", _catH, Pressed.MinCm, top, Extrusion.StepCm, " cm", v => _catH = (int)v, "cath" + pid);
        Slider("Length", _catL, Math.Max(Pressed.MinCm, die.LengthMin), len, Extrusion.StepCm, " cm", v => _catL = (int)v, "catl" + pid);
        if (die.Materials.Length > 0)
        {
            if (Array.IndexOf(die.Materials, _catMat) < 0)
                _catMat = die.Materials[0];
            MatCombo("catmat" + pid, RecyclingTable.Current.NameOf(_catMat), die.Materials.Select(m => RecyclingTable.Current.NameOf(m)), v =>
                _catMat = die.Materials.FirstOrDefault(m => RecyclingTable.Current.NameOf(m) == v, _catMat));
        }
        var blank = pat.Preset with { W = (ushort)_catW, H = (ushort)_catH, L = (ushort)_catL, Material = _catMat, Growing = false };
        if (Pressed.Refusal(die, pat, blank) is { } no)
            Note($"Not pressed at this size: {no}");
        else if (WrapButton($"Use this pressed part##sdcatpress{pid}"))
            pick(Pressed.KeyOf(die, pat, blank));
        EndRow();
    }
}
