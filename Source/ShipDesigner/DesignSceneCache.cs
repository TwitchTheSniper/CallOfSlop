using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// What the page's JSON is made of, kept between edits (a slider let go took 5-15 s on the page, 2026-11-24): each body copy's mesh, each
/// connection's, each room's shell and interior, each window and the checks, as text under a key of everything it was made from. An edit
/// that leaves something's key alone sends the same text without building it again. A key holds every input: the bodies' shapes (not
/// their cladding or paint) for what only follows the skin, every room's plan for a room, the doors the checks place, and so on.
/// </summary>
public static partial class DesignScene
{
    /// <summary>A key for a mesh just made in a slot, new every time one is made, so the page builds its geometry once per key.</summary>
    private static string Made(string slot) => slot + "." + ++Ctx.Made;

    /// <summary>A mesh's text with its key, kept in a slot as <see cref="Part"/> keeps it.</summary>
    private static string MeshPart(string slot, string key, Func<DesignMesh> make) => Part(slot, key, () =>
    {
        var t = new StringBuilder();
        make().Write(t, Made(slot));
        return t.ToString();
    });

    /// <summary>The text under a slot when its key still matches, else made again and kept.</summary>
    private static string Part(string slot, string key, Func<string> make)
    {
        var parts = Ctx.Parts;
        if (parts.TryGetValue(slot, out var hit) && hit.Key == key)
            return hit.Json;
        var json = make();
        parts[slot] = (key, json);
        return json;
    }

    /// <summary>The checks, run again only when something they read changed: the design less its cladding, paint and room interiors.</summary>
    private static Check Checks(ShipDesign d)
    {
        var o = JsonNode.Parse(d.ToJson(false))!.AsObject();
        o.Remove("slice"); // (slicing changes how the ship is made, not what the checks read)
        foreach (var h in o["hulls"]!.AsArray())
        {
            h!.AsObject().Remove("clad");
            h.AsObject().Remove("cladFrom");
            h.AsObject().Remove("paint");
            h.AsObject().Remove("material");
            h.AsObject().Remove("damage");
        }
        foreach (var j in o["joins"]!.AsArray())
        {
            j!.AsObject().Remove("clad");
            j.AsObject().Remove("buttressClad");
            j.AsObject().Remove("matchClad");
            j.AsObject().Remove("matchButtress");
            j.AsObject().Remove("matchColour");
            j.AsObject().Remove("paint");
        }
        foreach (var r in o["rooms"]!.AsArray())
            foreach (var k in new[] { "interior", "ribSpacing", "panelColour", "trimColour", "lights", "floor", "wallStyle", "wallColour", "seed" })
                r!.AsObject().Remove(k);
        var key = o.ToJsonString();
        if (Ctx.Check is { } hit && hit.Key == key)
            return hit.C;
        var c = Run(d);
        Ctx.Check = (key, c);
        return c;
    }

    /// <summary>Every body's shape, for the keys of what follows the skin (rooms, windows, connections).</summary>
    private static string Shapes(ShipDesign d)
    {
        var k = new StringBuilder(d.Stacked ? "S" : "A");
        foreach (var h in d.Hulls)
            k.Append('|').Append(h.ShapeKey());
        foreach (var dk in d.Decks)
            k.Append('/').Append(ShipDesign.R(dk.Floor)).Append(',').Append(ShipDesign.R(dk.Height)).Append(',').Append(d.HullIndex(dk.Hull));
        return k.ToString();
    }

    /// <summary>Every room's plan (not its interior), for the keys of what another room's place changes (shells, edges, windows).</summary>
    private static string Plans(ShipDesign d)
    {
        var k = new StringBuilder();
        foreach (var r in d.Rooms)
        {
            var o = r.ToJson();
            foreach (var n in new[] { "interior", "ribSpacing", "panelColour", "trimColour", "lights", "floor", "wallStyle", "wallColour", "seed", "label" })
                o.Remove(n); // (a label is only text: typing one rebuilt every room, window and riser. Wear stays: a seat stands off a worn wall)
            k.Append(r.Id).Append(':').Append(o.ToJsonString()).Append('|');
        }
        return k.ToString();
    }

    /// <summary>A body's look less its cladding (a connection takes its colour from its first body).</summary>
    private static string Paint(HullBody? h)
    {
        if (h is null)
            return "";
        var o = h.ToJson();
        o.Remove("clad");
        o.Remove("material");
        return o.ToJsonString();
    }

    /// <summary>A body's JSON for its mesh's key: all but its materials, which the page applies (the mesh is the same in any).</summary>
    private static string MeshJson(HullBody h)
    {
        var o = h.ToJson();
        o.Remove("material");
        (o["clad"] as JsonObject)?.Remove("material");
        return o.ToJsonString();
    }

    private static string Doors(List<double[]> doors)
    {
        var k = new StringBuilder();
        foreach (var q in doors)
            k.Append(string.Join(",", q.Select(v => v.ToString("R")))).Append(';'); // (a doorway's size and kind too: DesignClad.DoorAt)
        return k.ToString();
    }
}
