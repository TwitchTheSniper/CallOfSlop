using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's engine panel (Karl, 2026-12-01: the game's thrusters and their add-ons, connected as the game's engines are): the
/// bell's mount and push, its train of add-ons front to back (each moved up or down, or taken off) and an add-on picker. The page has the
/// same (index.html engineControls); the model is DesignEngines.
/// </summary>
public sealed partial class Ui
{
    private string _engAdd = "";

    private void EngineControls(JsonElement p, int pid)
    {
        H3("Engine");
        var train = Arr(p, "train").Select(t => t.GetString() ?? "").ToList();
        var full = D(p, "engineFull");
        var force = D(p, "engineForce");
        var dyn = B(p, "engineDyn");
        if (dyn)
        {
            // The Dynamic Engine (Sean, 2026-12-06): its diameter sets every piece's size; the stack is picked from the engine kit below.
            var dia = D(p, "engineD", 2);
            Slider("Diameter", dia, ShipDesigner.DesignEngines.DynLeast, ShipDesigner.DesignEngines.DynMost, ShipDesigner.DesignEngines.DynStep, " m",
                v => Cmd(C("setPiece", ("id", pid), ("engineD", v))), "engd" + pid, ShipDesigner.DesignEngines.DynNew);
            Num("engdn" + pid, dia, v => Cmd(C("setPiece", ("id", pid), ("engineD", v))), ShipDesigner.DesignEngines.DynStep);
            Note($"Every piece is pressed to this size from the engine kit. Socket {D(p, "engineSocketD"):0.0} m; the engine reaches {D(p, "engineReach"):0.0} m into the hull, its bell {D(p, "engineLip"):0.0} m out.");
        }
        Note($"On a {Str(p, "engineMount")} through the skin. It pushes {Force(force)}{(force < full - 1 ? $" of its {Force(full)}" : "")}; {D(p, "engineKg"):0} kg with its train.");
        foreach (var why in Arr(p, "engineWhy"))
            Note(why.GetString() ?? "");
        void Send(List<string> t) => Cmd(C("setPiece", ("id", pid), ("train", new JsonArray([.. t.Select(n => (JsonNode)n)]))));
        Label(dyn ? "Stack, from the bell back" : "Add-ons, from the bell back");
        var adds = Arr(CAT, dyn ? "engineKit" : "engineAddOns").ToList();
        if (train.Count == 0)
            Note("None: the bell alone runs at a quarter. Add its works below.");
        for (var i = 0; i < train.Count; i++)
        {
            var a = adds.FirstOrDefault(x => Str(x, "name") == train[i]);
            ImGuiSafe.TextWrapped($"{i + 1}. {train[i]}{(Found(a) ? $" ({Str(a, "zone")}, {D(a, "length"):0.##} m)" : "")}");
            var at = i;
            Row();
            if (OnButton($"Up##sdeu{i}", false, i == 0))
                Send([.. train.Take(at - 1), train[at], train[at - 1], .. train.Skip(at + 1)]);
            Row();
            if (OnButton($"Down##sded{i}", false, i == train.Count - 1))
                Send([.. train.Take(at), train[at + 1], train[at], .. train.Skip(at + 2)]);
            Row();
            if (OnButton($"Remove##sdex{i}", false))
                Send([.. train.Where((_, j) => j != at)]);
        }
        var names = adds.Select(a => Str(a, "name")).ToList();
        if (names.Count > 0 && !names.Contains(_engAdd))
            _engAdd = names[0];
        MatCombo("engadd" + pid, _engAdd, names, v => _engAdd = v);
        Row();
        if (OnButton("Add to the back##sdeadd", false, train.Count >= ShipDesigner.DesignEngines.MaxTrain))
            Send([.. train, _engAdd]);
        Hint(dyn ? "Each piece is welded behind the one before it, on the bell's axis, into the hull, all at the engine's diameter. A bell needs a Reaction Chamber and a Fuel Injector, and from 2 MN a Turbopump Drive; hot pieces go first (chamber, jacket, reheat, gimbal, collar), then feed (injector, buffer, igniter, valves, filter), then supply (pump, sensor, selector)." : "Each add-on is welded behind the one before it, on the bell's axis, into the hull. The game's rules decide what they do: a bell needs its works (a Drive Core or Reaction Chamber; the XS a Fuel Injector too; bigger bells Fuel Pumps and Coolant Exchangers), and an XS train goes hot pieces first, then feed, then supply, all of one bore.");
        ShroudControls(p, pid);
    }

    /// <summary>A socketed engine's shroud (Sean, 2026-12-06; ShipDesigner.DesignShrouds): its style, length, trailing edge and paint. The page has the same (index.html shroudControls).</summary>
    private void ShroudControls(JsonElement p, int pid)
    {
        if (!p.TryGetProperty("shroud", out _))
            return;
        H3("Shroud");
        var cat = Get(CAT, "shrouds");
        var style = Str(p, "shroud");
        void Set(string k, JsonNode v) => Cmd(C("setPiece", ("id", pid), (k, v)));
        MatCombo("shroud" + pid, style, Arr(cat, "styles").Select(x => x.GetString() ?? ""), v => Set("shroud", v));
        if (style == ShipDesigner.DesignShrouds.None)
        {
            Hint("A ring of hull skin round the engine's socket, for looks: Collar, Cowl, Boat-tail, Petals (they open with the throttle and for an eject), Cage or Armoured box. It stays on the ship when the engine is ejected.");
            return;
        }
        Slider("Length", D(p, "shroudLen", ShipDesigner.DesignShrouds.DefLen), ShipDesigner.DesignShrouds.MinLen, ShipDesigner.DesignShrouds.MaxLen, ShipDesigner.DesignShrouds.LenStep, "%",
            v => Set("shroudLen", v), "shlen" + pid, ShipDesigner.DesignShrouds.DefLen);
        if (ShipDesigner.DesignShrouds.HasEdge(style))
        {
            Label("Edge");
            MatCombo("shedge" + pid, Str(p, "shroudEdge"), Arr(cat, "edges").Select(x => x.GetString() ?? ""), v => Set("shroudEdge", v));
        }
        if (ShipDesigner.DesignShrouds.Joins(style))
            Checkbox("Join neighbours (one shroud round engines side by side)##shjoin" + pid, !p.TryGetProperty("shroudJoin", out var sj) || sj.ValueKind != JsonValueKind.False, v => Set("shroudJoin", v));
        Label("Paint");
        MatCombo("shpaint" + pid, Str(p, "shroudPaint"), Arr(cat, "paints").Select(x => x.GetString() ?? ""), v => Set("shroudPaint", v));
        Note($"{D(p, "shroudL"):0.##} m long on a {D(p, "shroudD"):0.##} m socket. Looks only: it changes no thrust, heat or armour, and stays on the ship when the engine is ejected.");
    }

    private static string Force(double n) => n >= 1e6 ? $"{n / 1e6:0.##} MN" : $"{n / 1e3:0} kN";
}
