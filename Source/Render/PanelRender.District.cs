using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Depot Wall Map's face (survival start brief L; <see cref="PanelDraw.District"/>, <see cref="DistrictPlan"/>): a painted map
/// on buff board, as a depot's wall chart would be. The old tracks in brown dashes, each spot a small symbol in its colour with its
/// name beside it (moved to the first side where it overlaps no other name), "you are here" in red, a north mark and a kilometre bar.
/// Laid out once per change like every card; a fixed handful of quads per spot and track leg.
/// </summary>
public static partial class PanelRender
{
    private static readonly Vector3 MapPaper = new(0.80f, 0.76f, 0.62f), MapInk = new(0.16f, 0.12f, 0.08f), MapTrack = new(0.45f, 0.30f, 0.16f);
    private static readonly List<(float X0, float Y0, float X1, float Y1)> _mapLabels = new(32);

    private static void DistrictLayout(Slot s, PanelCard card, Vector2 size)
    {
        var p = card.District!;
        var hw = size.X * 0.5f;
        var hh = size.Y * 0.5f;
        var rule = MathF.Min(size.X, size.Y) * 0.025f;
        Solid(s, -hw, -hh, hw, hh, MapPaper, 0);
        Solid(s, -hw + rule, hh - rule * 1.6f, hw - rule, hh - rule, MapInk, 1);
        Solid(s, -hw + rule, -hh + rule, hw - rule, -hh + rule * 1.6f, MapInk, 1);
        Solid(s, -hw + rule, -hh + rule * 1.6f, -hw + rule * 1.6f, hh - rule * 1.6f, MapInk, 1);
        Solid(s, hw - rule * 1.6f, -hh + rule * 1.6f, hw - rule, hh - rule * 1.6f, MapInk, 1);
        // The title along the top.
        var gh = size.Y * 0.045f;
        var gw = gh * CellW / CellH;
        _mapLabels.Clear();
        MapText(s, "DEPOT DISTRICT", 0, hh - rule * 2.6f - gh, gh, MapInk, true);
        // The map's box under it: aspect kept, north up.
        float x0 = -hw + rule * 3, x1 = hw - rule * 3, y0 = -hh + rule * 3, y1 = hh - rule * 3.6f - gh * 1.4f;
        var span = Vector2.Max(p.Max - p.Min, new Vector2(100f));
        var scale = MathF.Min((x1 - x0) / (span.X * 1.12f), (y1 - y0) / (span.Y * 1.2f));
        var mid = (p.Min + p.Max) * 0.5f;
        var c = new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
        Vector2 At(Vector2 v) => c + (v - mid) * scale;
        var line = MathF.Max(size.Y * 0.006f, 0.003f);
        foreach (var t in p.Tracks)
            for (var i = 1; i < t.Length; i++)
                MapLine(s, At(t[i - 1]), At(t[i]), line, MapTrack, true, 32);
        var cell = size.Y * 0.022f;
        var lh = size.Y * 0.04f;
        foreach (var spot in p.Spots) // (symbols first, so every name can keep off them)
            MapSymbol(s, spot.What, At(spot.At), cell, line);
        foreach (var spot in p.Spots)
        {
            var at = At(spot.At);
            _mapLabels.Add((at.X - cell, at.Y - cell, at.X + cell, at.Y + cell));
        }
        foreach (var spot in p.Spots)
            MapName(s, spot.Label, At(spot.At), cell * (spot.What == DistrictPlan.Kind.Nest ? 1.8f : 1.4f), lh, spot.What == DistrictPlan.Kind.Nest ? new Vector3(0.62f, 0.08f, 0.05f) : MapInk, -hw + rule * 2, hw - rule * 2, -hh + rule * 2, hh - rule * 2);
        // You are here.
        if (float.IsFinite(card.DistrictHere.X))
        {
            var here = At(card.DistrictHere);
            var red = new Vector3(0.8f, 0.1f, 0.06f);
            Solid(s, here.X - cell * 0.45f, here.Y - cell * 0.45f, here.X + cell * 0.45f, here.Y + cell * 0.45f, red, 3);
            // (named in a key at the foot, not beside the dot: it hangs in the depot, where the names are thickest)
            var kh = lh * 0.8f;
            var kw = kh * CellW / CellH * 12;
            Solid(s, x1 - kw - kh * 1.4f, y0, x1 - kw - kh * 0.4f, y0 + kh, red, 3);
            MapText(s, "YOU ARE HERE", x1 - kw * 0.5f, y0, kh, red, false);
        }
        // North, top right of the box: an upright bar with N over it.
        var nx = x1 - gw;
        Solid(s, nx - line * 0.6f, y1 - gh * 2.6f, nx + line * 0.6f, y1 - gh * 1.1f, MapInk, 2);
        Glyph(s, 'N', nx - gw * 0.5f, y1 - gh, gw, gh, MapInk);
        // A kilometre bar, bottom left.
        var km = 1000f * scale;
        if (km < (x1 - x0) * 0.6f)
        {
            Solid(s, x0, y0, x0 + km, y0 + line * 1.4f, MapInk, 2);
            Solid(s, x0, y0, x0 + line, y0 + line * 4, MapInk, 2);
            Solid(s, x0 + km - line, y0, x0 + km, y0 + line * 4, MapInk, 2);
            MapText(s, "1 KM", x0 + km * 0.5f, y0 + line * 5, lh * 0.8f, MapInk, false);
        }
    }

    /// <summary>A spot's symbol at <paramref name="at"/>, about <paramref name="cell"/> across.</summary>
    private static void MapSymbol(Slot s, DistrictPlan.Kind kind, Vector2 at, float cell, float line)
    {
        var h = cell * 0.5f;
        switch (kind)
        {
            case DistrictPlan.Kind.Depot: // (a building: a dark square with a pale middle)
                Solid(s, at.X - h * 1.3f, at.Y - h * 1.3f, at.X + h * 1.3f, at.Y + h * 1.3f, MapInk, 1);
                Solid(s, at.X - h * 0.6f, at.Y - h * 0.6f, at.X + h * 0.6f, at.Y + h * 0.6f, MapPaper, 2);
                break;
            case DistrictPlan.Kind.Crash: // (an X)
                MapLine(s, at - new Vector2(h), at + new Vector2(h), line * 1.4f, MapInk, false, 16);
                MapLine(s, at + new Vector2(-h, h), at + new Vector2(h, -h), line * 1.4f, MapInk, false, 16);
                break;
            case DistrictPlan.Kind.Nest: // (a red ring round where it is)
            {
                var r = cell * 1.1f;
                var red = new Vector3(0.62f, 0.08f, 0.05f);
                var w = line * 1.3f;
                Solid(s, at.X - r, at.Y + r - w, at.X + r, at.Y + r, red, 1);
                Solid(s, at.X - r, at.Y - r, at.X + r, at.Y - r + w, red, 1);
                Solid(s, at.X - r, at.Y - r, at.X - r + w, at.Y + r, red, 1);
                Solid(s, at.X + r - w, at.Y - r, at.X + r, at.Y + r, red, 1);
                break;
            }
            case DistrictPlan.Kind.Wreck: // (a dark wedge: a craft's plan)
                for (var k = 0; k < 4; k++)
                {
                    var w = h * (1 - k / 4f);
                    Solid(s, at.X - w, at.Y - h + k * h * 0.5f, at.X + w, at.Y - h + (k + 1) * h * 0.5f, new Vector3(0.18f, 0.24f, 0.32f), 1);
                }
                break;
            default: // (ore and ground: a dot in its colour)
            {
                var col = kind switch
                {
                    DistrictPlan.Kind.Iron => new Vector3(0.55f, 0.22f, 0.12f),
                    DistrictPlan.Kind.Copper => new Vector3(0.85f, 0.45f, 0.12f),
                    DistrictPlan.Kind.Stone => new Vector3(0.45f, 0.44f, 0.42f),
                    DistrictPlan.Kind.Sand => new Vector3(0.78f, 0.64f, 0.32f),
                    _ => MapInk,
                };
                Solid(s, at.X - h, at.Y - h, at.X + h, at.Y + h, MapInk, 1);
                Solid(s, at.X - h + line * 0.7f, at.Y - h + line * 0.7f, at.X + h - line * 0.7f, at.Y + h - line * 0.7f, col, 2);
                break;
            }
        }
    }

    /// <summary>A name beside a point: right of it, else left, below or above, wherever it overlaps no name or symbol yet, kept on the board.</summary>
    private static void MapName(Slot s, string text, Vector2 at, float gap, float gh, Vector3 colour, float minX, float maxX, float minY, float maxY)
    {
        var gw = gh * CellW / CellH;
        var w = gw * text.Length;
        Span<Vector2> tries = [new(at.X + gap, at.Y - gh * 0.5f), new(at.X - gap - w, at.Y - gh * 0.5f), new(at.X - w * 0.5f, at.Y - gap - gh), new(at.X - w * 0.5f, at.Y + gap)];
        var pick = tries[0];
        for (var k = 0; k < tries.Length; k++)
        {
            var q = new Vector2(SafeMath.Clamp(tries[k].X, minX, maxX - w), SafeMath.Clamp(tries[k].Y, minY, maxY - gh));
            if (k == 0)
                pick = q;
            if (!Overlaps(q.X, q.Y, q.X + w, q.Y + gh))
            {
                pick = q;
                break;
            }
        }
        _mapLabels.Add((pick.X, pick.Y, pick.X + w, pick.Y + gh));
        for (var k = 0; k < text.Length; k++)
            if (text[k] > 32)
                Glyph(s, text[k], pick.X + k * gw, pick.Y, gw, gh, colour);

        static bool Overlaps(float x0, float y0, float x1, float y1)
        {
            foreach (var r in _mapLabels)
                if (x0 < r.X1 && x1 > r.X0 && y0 < r.Y1 && y1 > r.Y0)
                    return true;
            return false;
        }
    }

    /// <summary>A line of text <paramref name="gh"/> tall, centred on <paramref name="x"/> (or starting there), its foot at <paramref name="y"/>.</summary>
    private static void MapText(Slot s, string text, float x, float y, float gh, Vector3 colour, bool bold)
    {
        var gw = gh * CellW / CellH;
        var left = x - gw * text.Length * 0.5f;
        for (var k = 0; k < text.Length; k++)
            if (text[k] > 32)
            {
                Glyph(s, text[k], left + k * gw, y, gw, gh, colour);
                if (bold)
                    Glyph(s, text[k], left + k * gw + gw * 0.06f, y, gw, gh, colour);
            }
    }
}
