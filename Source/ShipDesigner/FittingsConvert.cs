using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

// TEMPORARY (phase 4's one rewrite of the designs): an old wall piece's kind read as its function and variant. Deleted before the merge.
public static class FittingsConvert
{
    public static void Convert(JsonObject o)
    {
        if ((string?)o["kind"] is not { } kind || Fittings.IsFunction(kind))
            return;
        var part = (string?)o["part"];
        Fittings.Variant? v = null;
        foreach (var x in Fittings.Variants)
            if (x.Name == kind)
                v = x;
        if (v is null)
            return;
        if (part is { Length: > 0 })
            foreach (var x in Fittings.Variants)
                if (x.Function == v.Function && x.Part == part)
                    v = x;
        o["kind"] = v.Function;
        o["maker"] = v.Maker;
        o["variant"] = v.Name;
        o.Remove("part");
    }
}
