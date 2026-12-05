using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's Stock tab mark (UiPlannerStock.cs): the store a row was clicked for, outlined (a pad: every tile of it) with a
/// beam standing up from it for <see cref="StockMarkSeconds"/>, so it can be found in a big works. This peer's own; nothing on the wire.
/// The tiles are listed once when marked (a pad's tiles are welded: their numbers outlast the rebuilds a working works makes); a frame draws at most <see cref="MaxStockMarkTiles"/> outlines and one beam.
/// </summary>
public static partial class ConstructRender
{
    public const double StockMarkSeconds = 10;
    public const int MaxStockMarkTiles = 128;
    public const float StockBeamMetres = 40f;

    private static Construct? _stockMarkBody;
    private static int _stockMarkPart = -1, _stockMarkTileN;
    private static ushort _stockMarkDef;
    private static double _stockMarkUntil;
    private static readonly int[] _stockMarkTiles = new int[MaxStockMarkTiles];

    /// <summary>Marks store <paramref name="part"/> on <paramref name="c"/> (a pad's owner tile marks the whole pad) for ten seconds.</summary>
    public static void MarkStock(Construct c, int part, double now)
    {
        if (part < 0 || part >= c.PartCount)
            return;
        (_stockMarkBody, _stockMarkPart, _stockMarkDef, _stockMarkUntil, _stockMarkTileN) = (c, part, c.Parts[part].Def, now + StockMarkSeconds, 0);
        _stockMarkTiles[_stockMarkTileN++] = part;
        if (c.PadOwner.Length > 0)
            for (var t = 0; t < c.PartCount && t < c.PadOwner.Length && _stockMarkTileN < MaxStockMarkTiles; t++)
                if (t != part && c.PadOwner[t] == part)
                    _stockMarkTiles[_stockMarkTileN++] = t;
    }

    /// <summary>The store marked on <paramref name="c"/> now, or -1.</summary>
    public static int StockMarked(Construct c, double now) =>
        ReferenceEquals(_stockMarkBody, c) && now < _stockMarkUntil && Same(c) ? _stockMarkPart : -1;

    // (the marked part is still there: a works hands pieces on and rebuilds every few seconds, and its stores keep their numbers then)
    private static bool Same(Construct c) => _stockMarkPart < c.PartCount && c.Parts[_stockMarkPart].Def == _stockMarkDef;

    /// <summary>The marked store's box in the body's rest frame (false: none on this body now).</summary>
    public static bool StockMarkAt(Construct c, double now, out Vector3 min, out Vector3 max)
    {
        min = max = default;
        if (StockMarked(c, now) < 0)
            return false;
        var any = false;
        for (var k = 0; k < _stockMarkTileN; k++)
            if (_stockMarkTiles[k] < c.PartCount)
            {
                c.RestBounds(_stockMarkTiles[k], out var lo, out var hi);
                (min, max, any) = any ? (Vector3.Min(min, lo), Vector3.Max(max, hi), true) : (lo, hi, true);
            }
        return any;
    }

    private static void DrawStockMark(Renderer gfx, double now, float pulse)
    {
        if (_stockMarkBody is not { } c || now >= _stockMarkUntil)
        {
            _stockMarkBody = null;
            return;
        }
        if (!Same(c))
            return; // (its parts moved: the mark would name another)
        var cyan = new Vector3(0.3f, 0.9f, 1f);
        var fade = (float)Math.Min(1.0, (_stockMarkUntil - now) / 1.5);
        var top = new Vector3(float.MinValue);
        var mid = Vector3.Zero;
        var n = 0;
        for (var k = 0; k < _stockMarkTileN; k++)
        {
            var p = _stockMarkTiles[k];
            if (p >= c.PartCount)
                continue;
            Outline(gfx, c, p, cyan, (0.3f + 0.15f * pulse) * fade);
            var at = PartCentre(c, p);
            mid += at;
            n++;
            top = Vector3.Max(top, at);
        }
        if (n == 0)
            return;
        mid /= n;
        c.WorldFrame(c.Parts[_stockMarkPart].Seg, out var q, out _);
        var up = Vector3.Transform(Vector3.UnitY, q);
        var foot = mid + up * 0.5f;
        var head = foot + up * StockBeamMetres;
        var d = head - foot;
        var x = MathF.Abs(up.Y) < 0.95f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, up)) : Vector3.UnitX;
        var y = Vector3.Cross(up, x);
        var basis = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1);
        gfx.Draw(Matrix4x4.CreateScale(0.25f, 0.25f, d.Length()) * basis * Matrix4x4.CreateTranslation((foot + head) * 0.5f), cyan, (0.45f + 0.25f * pulse) * fade, mode: 2);
        gfx.Draw(Matrix4x4.CreateScale(0.9f) * Matrix4x4.CreateTranslation(head), cyan, 0.8f * fade, mode: 2);
    }
}
