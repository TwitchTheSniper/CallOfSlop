using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Store labels and level marks (docs/sandbox/constructs/storage-and-cargo.md, "Labels and level marks"; storage brief E, 2026-12-05).
/// <list type="bullet">
/// <item>A <b>label</b>: a small light plate on the front edge of each stocked Shelf Bay slot, and on the side of a Pad Tile pad or a
/// Piece Rack facing the eye, carrying the picture of what it holds (the inventory atlas tile the backpack strip uses) and its count:
/// up to three kinds, then "+N". The plate is a lit box; the pictures and text are <see cref="WorldTiles"/> quads (one draw for all the
/// text, one per atlas page for the pictures, whatever the number of labels).</item>
/// <item>A <b>level mark</b>: a dark gauge strip up the side of a bin marked <c>"gauge"</c> (the Ore Bunkers and Silo, the Surge
/// Hopper) or a walled Storage Volume, facing the eye, filled to the store's level in its material's colour, with ticks at the
/// quarters, from the floor of what it holds to its top: read from 40 m and more.</item>
/// </list>
/// Everything is read from the store each frame on each peer (nothing on the wire); a label past its range or facing away costs a
/// few comparisons. Nothing allocates in a steady frame.
/// </summary>
public static class StoreLabels
{
    /// <summary>How far off a shelf's labels, a pad's or rack's and a level mark are drawn (metres).</summary>
    public const float ShelfRange = 18f, PadRange = 60f, GaugeRange = 160f;

    public const int MaxKinds = 3; // kinds a label names; past that "+N"

    public static readonly Vector3 Card = new(0.86f, 0.84f, 0.76f), Ink = new(0.06f, 0.06f, 0.07f), GaugeBack = new(0.09f, 0.095f, 0.1f), GaugeTick = new(0.85f, 0.82f, 0.7f);
    private const float PlateT = 0.006f; // a plate's thickness
    private const float Proud = 0.003f; // pictures and text stand this far off the plate's face

    /// <summary>Labels and gauges drawn last frame (a check, the F9 window).</summary>
    public static int LastLabels, LastGauges;
    private static int _frameLabels, _frameGauges;

    /// <summary>Starts a frame's count (ConstructRender.Draw).</summary>
    public static void Begin()
    {
        LastLabels = _frameLabels;
        LastGauges = _frameGauges;
        _frameLabels = _frameGauges = 0;
    }

    // ---- what a plate shows ---------------------------------------------------------------------------------------------------

    [ThreadStatic] private static ushort[]? _kinds;
    [ThreadStatic] private static int[]? _counts;

    /// <summary>A store's kinds, most first, into the scratch lists: at most <see cref="MaxKinds"/> named; returns how many, and the rest's kinds.</summary>
    private static int TopKinds(CStore st, out int more)
    {
        _kinds ??= new ushort[MaxKinds];
        _counts ??= new int[MaxKinds];
        int n = 0, total = 0;
        for (var k = 0; k < st.KindN; k++)
        {
            var count = st.KindCount![k];
            if (count <= 0)
                continue;
            total++;
            if (n == MaxKinds && count <= _counts[n - 1])
                continue;
            var at = Math.Min(n, MaxKinds - 1); // (the last place, dropped when full)
            while (at > 0 && _counts[at - 1] < count)
            {
                (_kinds[at], _counts[at]) = (_kinds[at - 1], _counts[at - 1]);
                at--;
            }
            (_kinds[at], _counts[at]) = (st.KindDef![k], count);
            n = Math.Min(n + 1, MaxKinds);
        }
        more = total - n;
        return n;
    }

    /// <summary>The width a plate of these kinds takes at height <paramref name="h"/>.</summary>
    private static float Width(int n, int more, float h)
    {
        Span<char> buf = stackalloc char[12];
        var pad = h * 0.12f;
        var w = pad;
        for (var k = 0; k < n; k++)
            w += h * 0.8f + pad * 0.4f + WorldTiles.TextWidth(WorldTiles.CountText(buf, _counts![k]), h * 0.42f) + pad;
        if (more > 0)
            w += WorldTiles.TextWidth(1 + Digits(more), h * 0.42f) + pad;
        return w;
    }

    private static int Digits(int v) => v < 10 ? 1 : v < 100 ? 2 : v < 1000 ? 3 : 4;

    /// <summary>
    /// A plate: a lit card box at <paramref name="at"/> (in <paramref name="frame"/>'s space, as gfx.Draw takes it), its face out along
    /// <paramref name="n"/>, <paramref name="up"/> up its face (unit vectors in the same space), and the first <paramref name="kinds"/>
    /// of the scratch lists on it, laid out from its left (the text squeezed to fit a fixed <paramref name="width"/>).
    /// </summary>
    private static void Plate(Renderer gfx, in Matrix4x4 frame, Vector3 at, Vector3 n, Vector3 up, float h, float width, int kinds, int more)
    {
        var right = Vector3.Cross(up, n);
        var model = new Matrix4x4(
            right.X * width, right.Y * width, right.Z * width, 0,
            up.X * h, up.Y * h, up.Z * h, 0,
            n.X * PlateT, n.Y * PlateT, n.Z * PlateT, 0,
            at.X, at.Y, at.Z, 1) * frame;
        gfx.Draw(model, Card, 1f, mode: 0);
        _frameLabels++;
        // The quads, in the render origin's frame.
        var shift = gfx.Relative ? Vector3.Zero : gfx.Origin;
        var c = Vector3.Transform(at + n * (PlateT * 0.5f + Proud), frame) - shift;
        var r = Vector3.Normalize(Vector3.TransformNormal(right, frame));
        var u = Vector3.Normalize(Vector3.TransformNormal(up, frame));
        Span<char> buf = stackalloc char[12];
        var pad = h * 0.12f;
        var pic = h * 0.8f;
        var th = h * 0.42f;
        var need = Width(kinds, more, h);
        var squeeze = need > width ? width / need : 1f; // (a narrow slot: everything smaller, the plate as it is)
        pad *= squeeze;
        pic *= squeeze;
        th *= squeeze;
        var x = -MathF.Min(need * squeeze, width) * 0.5f + pad; // (what it shows, centred on the plate)
        for (var k = 0; k < kinds; k++)
        {
            WorldTiles.QueuePart(_kinds![k], c + r * (x + pic * 0.5f), r * (pic * 0.5f), u * (pic * 0.5f), 0.9f);
            x += pic + pad * 0.4f;
            var len = WorldTiles.CountText(buf, _counts![k]);
            x += WorldTiles.QueueText(buf[..len], c + r * x, r, u, th, Ink) + pad;
        }
        if (more > 0)
        {
            buf[0] = '+';
            var len = 1 + Digit(buf[1..], more);
            WorldTiles.QueueText(buf[..len], c + r * x, r, u, th, Ink);
        }
    }

    private static int Digit(Span<char> to, int v)
    {
        var len = Digits(Math.Min(v, 9999));
        v = Math.Min(v, 9999);
        for (var k = len - 1; k >= 0; k--)
        {
            to[k] = (char)('0' + v % 10);
            v /= 10;
        }
        return len;
    }

    /// <summary>The eye in the space a frame's model matrices are drawn in (relative to the render origin, or the world's).</summary>
    private static Vector3 Eye(Renderer gfx) => gfx.Relative ? gfx.CameraPosition - gfx.Origin : gfx.CameraPosition;

    private static readonly Dictionary<ConstructPartDef, bool> _shelf = new(64);

    /// <summary>A Shelf Bay (ShelfParts.cs): its rack slots open at the front (+z), each holding one kind. Hexkey bays keep their own look.</summary>
    private static bool IsShelfBay(ConstructPartDef d)
    {
        if (_shelf.Count > 4096)
            _shelf.Clear(); // (defs of earlier part loads: a reload or a mod)
        if (!_shelf.TryGetValue(d, out var yes))
            _shelf[d] = yes = d.Section == "Shelves" && d.Name.Contains("Shelf Bay", StringComparison.Ordinal) && !d.Name.StartsWith("Hexkey", StringComparison.Ordinal);
        return yes;
    }

    // ---- shelves ------------------------------------------------------------------------------------------------------------

    /// <summary>A Shelf Bay's labels: a plate under each stocked slot's front edge naming its kind and count. <paramref name="frame"/> is the part's segment frame (seg * body).</summary>
    public static void Shelf(Renderer gfx, in CPart p, ConstructPartDef cd, CStore st, in Matrix4x4 frame)
    {
        if (!WorldTiles.Open || !IsShelfBay(cd))
            return;
        var eye = Eye(gfx);
        var centre = Vector3.Transform(p.Pos, frame);
        var reach = (cd.BoundsMax - cd.BoundsMin).Length() * 0.5f + ShelfRange;
        if (Vector3.DistanceSquared(eye, centre) > reach * reach)
            return;
        var n = Rot24.Apply(p.Rot, Vector3.UnitZ);
        var up = Rot24.Apply(p.Rot, Vector3.UnitY);
        if (Vector3.Dot(eye - centre, Vector3.TransformNormal(n, frame)) <= 0)
            return; // (seen from behind: the bay's back)
        _kinds ??= new ushort[MaxKinds];
        _counts ??= new int[MaxKinds];
        for (var k = 0; k < st.SlotCount && k < cd.Slots.Length; k++)
        {
            ref readonly var s = ref cd.Slots[k];
            if (!s.Rack || st.Def[k] == ConstructParts.None || st.Count[k] == 0)
                continue;
            var w = s.Max.X - s.Min.X;
            var h = Math.Clamp(w * 0.16f, 0.05f, 0.12f);
            // Under the slot's floor, over the board's front edge, inside the bay's front face (a part set flush in front can't cut it);
            // the bottom tier's sits up on its floor instead, so it never sinks below the bay.
            var y = MathF.Max(s.Min.Y - h * 0.5f - 0.002f, cd.BoundsMin.Y + h * 0.5f + 0.005f);
            var local = new Vector3((s.Min.X + s.Max.X) * 0.5f, y, cd.BoundsMax.Z - PlateT * 0.5f - 0.003f);
            var at = p.Pos + Rot24.Apply(p.Rot, local);
            if (Vector3.DistanceSquared(eye, Vector3.Transform(at, frame)) > ShelfRange * ShelfRange)
                continue;
            (_kinds[0], _counts[0]) = (st.Def[k], st.Count[k]);
            Plate(gfx, frame, at, n, up, h, w * 0.92f, 1, 0);
        }
    }

    // ---- pads and piece racks -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A Pad Tile pad's or a Piece Rack's label: one plate on the side of its hold facing the eye, standing on the hold's floor just
    /// outside it, naming its kinds most first. <paramref name="frame"/> is the rack part's frame as its pieces are drawn.
    /// </summary>
    public static void Rack(Renderer gfx, ConstructPartDef rd, CStore st, in Matrix4x4 frame)
    {
        if (!WorldTiles.Open || st.KindN == 0 || st.KindCount == null)
            return;
        ConstructRackPack.Hold(rd, out var lo, out var hi);
        var eye = Eye(gfx);
        var mid = (lo + hi) * 0.5f;
        var span = new Vector2(hi.X - lo.X, hi.Z - lo.Z);
        var reach = span.Length() * 0.5f + PadRange;
        if (Vector3.DistanceSquared(eye, Vector3.Transform(mid, frame)) > reach * reach || !Matrix4x4.Invert(frame, out var inv))
            return;
        var e = Vector3.Transform(eye, inv);
        // The side facing the eye: the one it stands furthest out past, measured against the hold's size.
        var dx = (e.X - mid.X) / MathF.Max(0.1f, span.X);
        var dz = (e.Z - mid.Z) / MathF.Max(0.1f, span.Y);
        Vector3 n;
        float face, along;
        if (MathF.Abs(dx) > MathF.Abs(dz))
        {
            n = new Vector3(MathF.Sign(dx), 0, 0);
            face = dx > 0 ? MathF.Max(hi.X, rd.BoundsMax.X) : MathF.Min(lo.X, rd.BoundsMin.X);
            along = span.Y;
        }
        else
        {
            n = new Vector3(0, 0, dz >= 0 ? 1 : -1);
            face = dz >= 0 ? MathF.Max(hi.Z, rd.BoundsMax.Z) : MathF.Min(lo.Z, rd.BoundsMin.Z);
            along = span.X;
        }
        var kinds = TopKinds(st, out var more);
        if (kinds == 0)
            return;
        var h = Math.Clamp(along * 0.06f, 0.16f, 0.42f);
        var width = MathF.Min(Width(kinds, more, h), along * 0.95f);
        var local = n.X != 0 ? new Vector3(face + n.X * (0.012f + PlateT * 0.5f), lo.Y + h * 0.5f + 0.01f, mid.Z) : new Vector3(mid.X, lo.Y + h * 0.5f + 0.01f, face + n.Z * (0.012f + PlateT * 0.5f));
        Plate(gfx, frame, local, n, Vector3.UnitY, h, width, kinds, more);
    }

    // ---- level marks ----------------------------------------------------------------------------------------------------------

    /// <summary>Has a level mark: a bin marked "gauge", or a walled Storage Volume.</summary>
    public static bool HasGauge(in CPart p, ConstructPartDef d) => d.Gauge || ConstructStoreVolume.Walled(p, d);

    /// <summary>
    /// A bin's level mark: a dark strip up the middle of the side facing the eye, from the floor of what it holds to its top, filled
    /// to its level in the fill's colour, ticks at the quarters. <paramref name="frame"/> is the part's segment frame (seg * body); the
    /// boxes are in that segment's space as the fill's are.
    /// </summary>
    public static int Gauge(Renderer gfx, Construct c, int part, CStore st, in Matrix4x4 frame)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (!HasGauge(p, d) || p.Broken)
            return 0;
        Vector3 min, max, outMin, outMax;
        if (d.IsVolumeStore)
        {
            ConstructStoreVolume.Usable(c, part, out min, out max);
            var grow = new Vector3(ConstructStoreVolume.WallT + 0.01f);
            (outMin, outMax) = (min - grow, max + grow); // (round its walls)
        }
        else
        {
            Vector3 a = p.Pos + Rot24.Apply(p.Rot, d.FillMin), b = p.Pos + Rot24.Apply(p.Rot, d.FillMax);
            (min, max) = (Vector3.Min(a, b), Vector3.Max(a, b));
            Vector3 ba = p.Pos + Rot24.Apply(p.Rot, d.BoundsMin), bb = p.Pos + Rot24.Apply(p.Rot, d.BoundsMax);
            (outMin, outMax) = (Vector3.Min(Vector3.Min(ba, bb), min), Vector3.Max(Vector3.Max(ba, bb), max));
        }
        var eye = Eye(gfx);
        var mid = (outMin + outMax) * 0.5f;
        var reach = (outMax - outMin).Length() * 0.5f + GaugeRange;
        if (Vector3.DistanceSquared(eye, Vector3.Transform(mid, frame)) > reach * reach || !Matrix4x4.Invert(frame, out var inv))
            return 0;
        var e = Vector3.Transform(eye, inv);
        var upV = Rot24.Apply(p.Rot, Vector3.UnitY);
        var ax = MathF.Abs(upV.X) > 0.5f ? 0 : MathF.Abs(upV.Y) > 0.5f ? 1 : 2;
        var sign = upV[ax] > 0 ? 1f : -1f;
        int s1 = (ax + 1) % 3, s2 = (ax + 2) % 3;
        // The side facing the eye.
        var size = outMax - outMin;
        var d1 = (e[s1] - mid[s1]) / MathF.Max(0.1f, size[s1]);
        var d2 = (e[s2] - mid[s2]) / MathF.Max(0.1f, size[s2]);
        var side = MathF.Abs(d1) >= MathF.Abs(d2) ? s1 : s2;
        var out1 = (side == s1 ? d1 : d2) >= 0 ? 1f : -1f;
        var across = side == s1 ? s2 : s1;
        var len = max[ax] - min[ax];
        if (len < 0.3f)
            return 0;
        var share = 0f;
        if (ConstructStorage.FillBox(c, part, st, out _, out var fh))
            share = Math.Clamp(fh[ax] * 2f / len, 0, 1);
        var gw = Math.Clamp(size[across] * 0.08f, 0.15f, 0.5f);
        var faceAt = (out1 > 0 ? outMax[side] : outMin[side]) + out1 * 0.012f;
        var floor = sign > 0 ? min[ax] : max[ax];
        var colour = st.Amount > 0 ? RecyclingTable.Current.ColourOf(st.Material) : ConstructStoreVolume.PartsColour;
        var drawn = 0;
        // The backing strip, the whole height; the fill in front of it; the ticks in front of that (each a few mm out: no shared face).
        drawn += Strip(gfx, frame, ax, side, across, mid[across], floor, sign * len, faceAt + out1 * 0.01f, 0.02f, gw, GaugeBack);
        if (share > 0.004f)
            drawn += Strip(gfx, frame, ax, side, across, mid[across], floor + sign * 0.01f, sign * MathF.Max(0.02f, len * share - 0.02f), faceAt + out1 * 0.023f, 0.006f, gw * 0.72f, colour * 1.08f);
        for (var q = 1; q < 4; q++)
            drawn += Strip(gfx, frame, ax, side, across, mid[across], floor + sign * (len * q / 4f - 0.012f), sign * 0.024f, faceAt + out1 * 0.029f, 0.004f, gw * (q == 2 ? 1.1f : 0.9f), GaugeTick);
        _frameGauges++;
        return drawn;
    }

    /// <summary>One box of a gauge: along axis <paramref name="ax"/> from <paramref name="from"/> for <paramref name="run"/> (signed), centred at <paramref name="faceAt"/> on <paramref name="side"/> and at <paramref name="acrossAt"/>.</summary>
    private static int Strip(Renderer gfx, in Matrix4x4 frame, int ax, int side, int across, float acrossAt, float from, float run, float faceAt, float thick, float width, Vector3 colour)
    {
        Vector3 centre = default, half = default;
        centre[ax] = from + run * 0.5f;
        half[ax] = MathF.Abs(run) * 0.5f;
        centre[side] = faceAt;
        half[side] = thick * 0.5f;
        centre[across] = acrossAt;
        half[across] = width * 0.5f;
        gfx.Draw(Matrix4x4.CreateScale(half * 2) * Matrix4x4.CreateTranslation(centre) * frame, colour, 1f, mode: 0);
        return 1;
    }
}
