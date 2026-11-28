using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The ship slicer's decks at the works (Sean, 2026-11-28: "long, wide bands that get assembled together into a deck ... sub-assemblies
/// built off the main pads"; his card: "Split decks fore and aft"; and "I want these kind of decisions to be exposed to the player"): each
/// deck of the sliced blueprint is cut along the ship on its bands' edges into pieces of at most the Slice tab's Deck piece length
/// (<see cref="SliceSettings.DeckPiece"/>, 0 the whole deck), as equal as the bands allow, and more when a piece fits no oven's hearth. A
/// piece of two or more strips is a baked part, <c>Baked (#hash)</c>, whose design is its strips where they lie (carried in the blueprint's
/// "bakedDesigns", so every reader knows it): a line's Bake Oven takes its order as a sub-kit's (<see cref="BakeKits.SubOf(string)"/>),
/// its line's station builds the strips its Laser Cutter cuts into the piece, the oven bakes it and rolls it out to the main pads, and the
/// main station sets it into the ship. A one-strip piece is its cut plate. Pieces go into the blueprint after the skin bands below their
/// floor, so a deck goes in before the skin closes over it.
/// </summary>
public static class SliceDecks
{
    /// <summary>
    /// The design's sliced blueprint, skin and decks (<see cref="DesignSlice.Blueprint"/>'s skin with the deck pieces added); null with why.
    /// <paramref name="said"/> is a line for the player on the decks ("" when there are none).
    /// </summary>
    public static string? Blueprint(ShipDesign d, out string why, out string said)
    {
        said = "";
        if (DesignSlice.Blueprint(d, out why) is not { } skinText)
            return null;
        var bp = JsonNode.Parse(skinText)!.AsObject();
        var steps = bp["steps"]!.AsArray();
        var r = DesignSlice.Slice(d);
        // (the skin's pieces in the blueprint's order, as DesignSlice.Blueprint lays them: step k is ps[k], its first the frame)
        var ps = r.Pieces.Where(p => p.Why.Length == 0).OrderBy(p => p.Band).ThenBy(p => p.Z0World).ThenBy(p => p.AY.Min()).ThenBy(p => p.Copy).ThenBy(p => p.Side).ToList();
        if (ps.Count != steps.Count)
            return Refuse(out why, "the skin's pieces and its blueprint disagree");
        var o = ps[0];
        var designs = new JsonArray();
        var inserts = new List<(int After, JsonObject Step)>();
        int decks = 0, pieces = 0, strips = 0, more = 0;
        foreach (var g in r.Decks.Where(s => s.Why.Length == 0).GroupBy(s => (s.Deck, s.Copy)).OrderBy(g => g.Key.Deck).ThenBy(g => g.Key.Copy))
        {
            var bands = g.GroupBy(s => s.Band).Select(b => (Z0: b.Min(s => s.Z0), Z1: b.Max(s => s.Z1), Strips: b.OrderBy(s => s.Part).ToList())).OrderBy(b => b.Z0).ToList();
            double z0 = bands[0].Z0, z1 = bands[^1].Z1, len = z1 - z0;
            var want = d.Slice.DeckPiece > 0 ? Math.Max(1, (int)Math.Ceiling(len / d.Slice.DeckPiece - 1e-9)) : 1;
            var k = Math.Min(want, bands.Count);
            List<List<DeckStrip>> split;
            while (true)
            {
                split = Split(bands, k, z0, len);
                if (k >= bands.Count || split.All(p => MakerRoutes.HearthFor(SizeOf(p)) < MakerRoutes.Ovens.Length))
                    break;
                k++; // (a piece no oven holds: one more, so the works can bake it)
            }
            more += Math.Max(0, k - want);
            decks++;
            var floor = g.First().Floor;
            // (after every skin band whose piece starts below this deck's floor: the deck goes in before the skin over it)
            var after = 0;
            for (var i = 0; i < ps.Count; i++)
                if (ps[i].Y0 + ps[i].AY.Min() <= floor)
                    after = i;
            foreach (var piece in split)
            {
                if (Step(piece, o, designs) is not { } st)
                    return Refuse(out why, $"deck {g.Key.Deck + 1}'s piece can't be kept as a baked part ({BakedParts.LastRefusal})");
                inserts.Add((after, st));
                pieces++;
                strips += piece.Count;
            }
        }
        if (decks == 0)
            return skinText;
        // (inserted from the back, so each "after" still names its skin step; "on": 0 stays the first skin piece)
        var all = steps.Select(s => s!.DeepClone()).ToList();
        foreach (var (after, st) in inserts.OrderByDescending(x => x.After).ThenByDescending(x => inserts.IndexOf(x)))
            all.Insert(after + 1, st);
        if (all.Count >= ushort.MaxValue)
            return Refuse(out why, $"{all.Count} steps: a Building Station builds fewer than {ushort.MaxValue}");
        var outBp = new JsonObject();
        foreach (var (key, val) in bp)
        {
            if (key == "steps")
                outBp["bakedDesigns"] = designs; // (ahead of the steps: ConstructBuild reads them first)
            outBp[key] = key == "steps" ? new JsonArray([.. all]) : val?.DeepClone();
        }
        outBp["description"] = (string?)bp["description"] + $" Decks: {decks} in {pieces} pieces of {strips} strips.";
        said = $"{decks} deck(s) in {pieces} piece(s)" + (more > 0 ? $", {more} more than the deck piece length asks, so every piece fits an oven" : "");
        return outBp.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    private static string? Refuse(out string why, string text)
    {
        why = text;
        return null;
    }

    /// <summary>The bands cut into <paramref name="k"/> runs along the ship, each ending on the band edge nearest its equal share.</summary>
    private static List<List<DeckStrip>> Split(List<(double Z0, double Z1, List<DeckStrip> Strips)> bands, int k, double z0, double len)
    {
        var cuts = new List<int>(); // (the first band of each piece after the first)
        var at = 1;
        for (var j = 1; j < k; j++)
        {
            var target = z0 + len * j / k;
            var best = -1;
            for (var b = at; b <= bands.Count - (k - j); b++)
                if (best < 0 || Math.Abs(bands[b].Z0 - target) < Math.Abs(bands[best].Z0 - target))
                    best = b;
            cuts.Add(best);
            at = best + 1;
        }
        var outp = new List<List<DeckStrip>>();
        var from = 0;
        foreach (var c in cuts.Append(bands.Count))
        {
            outp.Add(bands.Skip(from).Take(c - from).SelectMany(b => b.Strips).ToList());
            from = c;
        }
        return outp;
    }

    /// <summary>A piece's sides (m): across the ship, the plate's thickness, along it.</summary>
    private static Vector3 SizeOf(List<DeckStrip> p) =>
        new((float)(p.Max(s => s.X1) - p.Min(s => s.X0)), (float)DesignSlice.DeckThick, (float)(p.Max(s => s.Z1) - p.Min(s => s.Z0)));

    /// <summary>A strip's part origin in design metres (DesignSlice's StripOrigin: the sheet's U = 0 end, the middle of its width and thickness).</summary>
    private static Vector3 Origin(DeckStrip s) => new((float)s.X0, (float)(s.Floor - DesignSlice.DeckThick / 2), (float)((s.Z0 + s.Z1) / 2));

    /// <summary>
    /// A piece's step welded onto the skin's first piece: its cut plate alone, or its baked part (its design added to <paramref name="designs"/>);
    /// turned by <see cref="DesignSlice.DeckRot"/> (a strip's length runs across the ship). Null when its design can't be kept.
    /// </summary>
    private static JsonObject? Step(List<DeckStrip> piece, DesignSlice.SlicePiece o, JsonArray designs)
    {
        var f = Origin(piece[0]);
        var rot = new Quaternion((float)DesignSlice.DeckRot[0], (float)DesignSlice.DeckRot[1], (float)DesignSlice.DeckRot[2], (float)DesignSlice.DeckRot[3]);
        string part;
        var at = f; // (the part's origin in design metres)
        if (piece.Count == 1)
            part = piece[0].Key;
        else
        {
            // Each strip in the first strip's frame (the ship's x is its z, the ship's z its -x), unturned there: DesignSlice.DeckBlueprint's.
            var group = new (ConstructPartDef Def, Vector3 Pos, byte Rot, uint Paint, string Finish)[piece.Count];
            for (var i = 0; i < piece.Count; i++)
            {
                var p = Origin(piece[i]);
                if ((ConstructParts.Find(piece[i].Key) ?? Extrusion.Parse(piece[i].Key)) is not { } pd)
                {
                    BakedParts.LastRefusal = $"its strip {piece[i].Key} can't be made";
                    return null;
                }
                group[i] = (pd, new Vector3(-(p.Z - f.Z), p.Y - f.Y, p.X - f.X), 0, 0, "");
            }
            var text = BakedParts.DesignText(group, out var origin);
            if (BakedParts.Register(text) is not { } hash)
                return null;
            part = BakedParts.KeyOf(hash);
            if (!designs.Any(x => (string?)x == text))
                designs.Add(text);
            at = f + Vector3.Transform(origin, rot);
        }
        return new JsonObject
        {
            ["part"] = part,
            ["weld"] = new JsonObject
            {
                ["on"] = 0,
                ["pos"] = new JsonArray(R(at.X - o.X0), R(at.Y - o.Y0), R(at.Z - o.Z0World)),
                ["rot"] = new JsonArray(R(rot.X), R(rot.Y), R(rot.Z), R(rot.W)),
            },
        };
    }

    private static double R(double v) => Math.Round(v, 4);
}
