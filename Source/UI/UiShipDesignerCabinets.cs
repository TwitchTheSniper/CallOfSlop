using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// Hull cabinets in the game's Ship Designer (B3, ShipDesigner/DesignCabinets.cs; the page's are in tools/ship-designer/wwwroot/index.html,
/// drawCabinets and cabinetPanel): each column drawn from the scene's "cabinets" block and picked by a click; the Plan view's Cabinets
/// section arms Add column (a click in a room puts a 0.5 m column against its nearer wall) and shows what the cabinets add; a picked
/// column's panel sets each tier's fill and front, cut to the hull, a filler, its finish, or deletes it.
/// </summary>
public sealed partial class Ui
{
    private bool _cabTool;
    private bool _cabFiller;

    /// <summary>Each column's mesh, pickable ("cabinet"), a picked one lit.</summary>
    private void DrawCabinets()
    {
        foreach (var k in Arr(S, "cabinets"))
        {
            if (!Has(k, "mesh"))
                continue;
            var em = _selKind == "cabinet" && _selId == I(k, "id") ? 0x1d4f86u : 0;
            Add(GeoOf(Get(k, "mesh")), new Mat(0xffffff, Metal: 0.3f, Emissive: em, Order: 5), new DesignPick("cabinet", I(k, "id")), true, default, true);
        }
    }

    /// <summary>A click in the plan: with Add column armed, a column there; else a column hit before any room is picked. True when it was the cabinets'.</summary>
    private bool CabinetClick(float2 m)
    {
        if (_cabTool && Plan && Has(S, "plan") && PlanFloorPoint(m) is { } at)
        {
            var a = Cmd(new JsonObject { ["op"] = "addCabinet", ["deck"] = I(Get(S, "plan"), "deck"), ["x"] = at.X, ["z"] = at.Z, ["filler"] = _cabFiller });
            if (Str(a, "error") is { Length: > 0 } err)
                Toast(err);
            else
                Select("cabinet", I(a, "id"));
            return true; // (the tool stays armed: a run is laid a click a column)
        }
        foreach (var h in CastAt(m))
        {
            if (h.O.Pick is not { } p || p.Type is not ("cabinet" or "piece" or "riser" or "passage" or "room" or "door"))
                continue;
            if (p.Type != "cabinet")
                return false;
            Select("cabinet", p.Id);
            return true;
        }
        return false;
    }

    /// <summary>The Plan view's Cabinets section: Add column and the totals.</summary>
    private void CabinetsPanel()
    {
        if (!Fold("Hull cabinets##sdfcab"))
            return;
        if (Stacked)
        {
            Hint("Hull cabinets stand on decks along the ship: a stacked (tower) design has none.");
            return;
        }
        if (OnButton("Add column##sdcabadd", _cabTool))
        {
            _cabTool = !_cabTool;
            _sdTip = _cabTool ? "Click in a room near the wall a column goes against (0.5 m, snapped to the grid or its neighbour). Click Add column again to stop." : ModeTip;
        }
        Row();
        Checkbox("Filler (0.25 m)##sdcabfill", _cabFiller, v => _cabFiller = v);
        if (Has(S, "cabinetTotals"))
        {
            var t = Get(S, "cabinetTotals");
            ImGuiSafe.TextWrapped($"{I(t, "columns")} columns: {D(t, "kwh"):0} kWh, fuel {D(t, "fuel"):0} L, water {D(t, "water"):0} L, oxygen {D(t, "o2"):0}, air {D(t, "air"):0} m3/h, {I(t, "slots")} store slots");
            ImGuiSafe.TextWrapped(B(t, "lifeSupport") ? "Life support: oxygen, scrubber and air handler aboard." : "Life support: needs oxygen bottles, a CO2 scrubber and an air handler.");
        }
        Hint("Columns sit against the hull, sized to it: a base, a mid and (with headroom) a top tier, each a standard depth or trim. Behind them run the shells' chase and ledge (the Service layer).");
    }

    /// <summary>A picked column: its tiers' fills and fronts, cut to the hull, filler, finish, delete.</summary>
    private void CabinetSelPanel()
    {
        var k = ById(Arr(S, "cabinets"), _selId);
        if (!Found(k))
            return;
        var id = I(k, "id");
        H2("Cabinet column", B(k, "ok") ? $"frame {D(k, "z"):0.0}" : "can't stand");
        if (!B(k, "ok"))
            ImGuiSafe.TextColoredWrapped(new float4(1f, 0.42f, 0.31f, 1f), Str(k, "why"));
        ImGuiSafe.TextWrapped($"Aisle {D(k, "aisle"):0.00} m, chase {D(k, "chase"):0.00} m, ledge {D(k, "ledge"):0.00} m");
        var fills = Arr(S, "cabinetFills").ToList();
        var t = 0;
        foreach (var tier in Arr(k, "tiers"))
        {
            var ti = t++;
            var name = ti == 0 ? "Base" : ti == 1 ? "Mid" : "Top";
            if (!B(tier, "on"))
            {
                Label($"{name}: none (no headroom)");
                continue;
            }
            Label($"{name}: {D(tier, "depth"):0.00} m deep{(B(tier, "trim") ? " (trim)" : "")}");
            var key = Str(tier, "key");
            var shown = fills.FirstOrDefault(f => Str(f, "key") == key) is var sf && Found(sf) ? Str(sf, "name") : "Empty";
            ImGui.SetNextItemWidth(170 * _scale);
            if (ImGui.BeginCombo($"##sdcabf{ti}", shown))
            {
                if (ImGui.Selectable("Empty", key.Length == 0))
                    CabCmd(C("setCabinet", ("id", id), ("tier", ti), ("key", "")));
                foreach (var f in fills)
                    if ((I(f, "tiers") & (1 << ti)) != 0 && (!B(tier, "trim") || Str(f, "key") == "TRM") && ImGui.Selectable(Str(f, "name"), Str(f, "key") == key))
                        CabCmd(C("setCabinet", ("id", id), ("tier", ti), ("key", Str(f, "key"))));
                ImGui.EndCombo();
            }
            if (Str(tier, "fill").Length > 0 && Str(tier, "fill") != "TRM")
            {
                Row();
                ImGui.SetNextItemWidth(120 * _scale);
                if (ImGui.BeginCombo($"##sdcabfr{ti}", Str(tier, "front")))
                {
                    foreach (var fr in new[] { "SlideOut", "FlipDown", "FlipUp", "SwingAside" })
                        if (ImGui.Selectable(fr, fr == Str(tier, "front")))
                            CabCmd(C("setCabinet", ("id", id), ("tier", ti), ("front", fr)));
                    ImGui.EndCombo();
                }
            }
        }
        Checkbox("Cut to the hull##sdcabcut", B(k, "cut"), v => CabCmd(C("setCabinet", ("id", id), ("cutToHull", v))));
        Checkbox("Filler (0.25 m)##sdcabfl", B(k, "filler"), v => CabCmd(C("setCabinet", ("id", id), ("filler", v))));
        Label("Finish");
        foreach (var fin in new[] { "Traders", "Militia", "Salvagers" })
        {
            if (OnButton($"{fin}##sdcabfin{fin}", (Str(k, "finish") is { Length: > 0 } f0 ? f0 : "Traders") == fin))
                CabCmd(C("setCabinet", ("id", id), ("finish", fin)));
            Row();
        }
        ImGui.NewLine();
        ButtonRow("Move", [("1 column aft##sdcabma", () => CabCmd(C("setCabinet", ("id", id), ("z", D(k, "z") - D(k, "w"))))), ("1 column fore##sdcabmf", () => CabCmd(C("setCabinet", ("id", id), ("z", D(k, "z") + D(k, "w"))))),
            ("Other wall##sdcabside", () => CabCmd(C("setCabinet", ("id", id), ("side", -I(k, "side")))))]);
        if (ImGui.Button("Delete##sdcabdel"u8))
        {
            Cmd(C("delCabinet", ("id", id)));
            Select(null, 0);
        }
        Hint("In the game: hold a Cabinet fill (made at an Assembler) and press F on a tier to fit or swap it; F with empty hands takes a working fill out.");
    }

    private void CabCmd(JsonObject op)
    {
        var a = Cmd(op);
        if (Str(a, "error") is { Length: > 0 } err)
            Toast(err);
    }
}
