using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Refined stock in a bin, bunker, silo or Storage Volume (storage brief G, Sean 2026-12-05: looks only). A refined material's fill is drawn
/// as stacked stock by its family (<see cref="RecyclingTable.ShapeOf"/>): ingot stacks in crossed layers (metal, gold, bronze, copper),
/// longer darker billets (steel), sheets stacked flat with an edge gap (glass, laminate, circuit boards), bales on their sides (rubber,
/// cloth), plank and log stacks, crates and upright drums. Full layers below (one box), the top full layer and a part-built layer over it
/// as single pieces, so the level reads by the piece. Nothing changes in the rules: it stays bulk units. The piece grows with the box and
/// at most <see cref="StockAlong"/> pieces lie end to end and <see cref="StockAcross"/> side by side, so a layer is at most 72 draws
/// (two layers drawn) however big the store; past
/// <see cref="StockFar"/> metres it is the plain box. Cached shapes, posed by matrix: no allocation.
/// </summary>
public static partial class ConstructRender
{
    private const int StockAlong = 6, StockAcross = 12; // pieces end to end and side by side at most (a layer is at most 72 draws)
    private const float StockFar = 30f; // metres: past this the fill is one box
    private const int SheetLayers = 4; // sheets drawn one by one on top of a sheet stack
    private const float StockMargin = 0.08f; // the share of each side left bare at the walls

    /// <summary>A step through <paramref name="cells"/> cells that visits each once and spreads its first few apart (coprime with the count).</summary>
    private static int Stride(int cells)
    {
        var step = Math.Max(1, (int)(cells * 0.618f));
        while (step > 1 && Gcd(step, cells) != 1)
            step--;
        return step;
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    private const int PanePacks = 4, PanesPerPack = 7;
    private const float PaneLean = 6f * MathF.PI / 180f; // (6 degrees off upright)
    private static readonly Vector3 PaneFoot = new(0.22f, 0.22f, 0.24f); // a pack's dark timber foot

    /// <summary>
    /// Glass or laminate: panes on edge in leaning packs across the floor, as tall as the level (so it still reads), each pack on a dark foot,
    /// alternate panes a shade apart so the edges show. At most <see cref="PanePacks"/> x (<see cref="PanesPerPack"/> + 1) draws.
    /// </summary>
    private static int DrawPanes(Renderer gfx, Vector3 fc, Vector3 fh, Vector3 colour, in Matrix4x4 frame)
    {
        var alongX = fh.X >= fh.Z;
        var (len, wid) = alongX ? (fh.X * 2, fh.Z * 2) : (fh.Z * 2, fh.X * 2);
        len *= 1 - StockMargin;
        wid *= 1 - StockMargin;
        var turn = alongX ? Matrix4x4.Identity : Matrix4x4.CreateRotationY(MathF.PI / 2);
        var floor = fc.Y - fh.Y;
        var high = fh.Y * 2 - 0.06f; // (the foot under it)
        var tall = high / MathF.Cos(PaneLean);
        var lean = high * MathF.Tan(PaneLean);
        var packs = Math.Clamp((int)(len / MathF.Max(0.5f, lean + 0.6f)), 1, PanePacks);
        var cell = len / packs;
        var thick = Math.Clamp(cell * 0.03f, 0.012f, 0.04f);
        var gap = MathF.Min((cell - lean) / PanesPerPack, thick * 2.5f);
        var n = 0;
        for (var p = 0; p < packs; p++)
        {
            var start = -len * 0.5f + p * cell + (cell - lean - gap * PanesPerPack) * 0.5f;
            var foot = new Vector3(start + gap * PanesPerPack * 0.5f, floor + 0.03f, 0);
            gfx.Draw(Matrix4x4.CreateScale(gap * PanesPerPack + 0.04f, 0.06f, wid * 0.9f) * Matrix4x4.CreateTranslation(foot) * turn * Matrix4x4.CreateTranslation(fc.X, 0, fc.Z) * frame, PaneFoot, 1f, mode: 0);
            n++;
            for (var q = 0; q < PanesPerPack; q++)
            {
                var x = start + (q + 0.5f) * gap + lean * 0.5f;
                var at = new Vector3(x, floor + 0.062f + high * 0.5f, 0);
                var pane = Matrix4x4.CreateScale(thick, tall, wid * (q % 2 == 0 ? 1f : 0.96f)) * Matrix4x4.CreateRotationZ(-PaneLean);
                gfx.Draw(pane * Matrix4x4.CreateTranslation(at) * turn * Matrix4x4.CreateTranslation(fc.X, 0, fc.Z) * frame, colour * (q % 2 == 0 ? 1f : 0.78f), 1f, mode: 0);
                n++;
            }
        }
        return n;
    }

    /// <summary>How a stock family is drawn: (length, width, layer height) of one piece in metres, laid along x; its shape; flat stock.</summary>
    private readonly record struct StockPiece(Vector3 Size, ushort Shape, bool Sheet, bool Lying, float Tint, bool OnEdge = false);

    private static readonly ushort IngotShape = PartShapes.For(new PartBox { Shape = "wedge", Size = new Vector3(0.4f, 0.15f, 0.1f), Taper = new Vector2(0.82f, 0.72f) });
    private static readonly ushort BaleShape = PartShapes.For(new PartBox { Shape = "cylinder", Size = new Vector3(0.6f, 0.6f, 0.8f), Segments = 12 });
    private static readonly ushort LogShape = PartShapes.For(new PartBox { Shape = "cylinder", Size = new Vector3(0.35f, 0.35f, 2f), Segments = 10 });
    private static readonly ushort DrumShape = PartShapes.For(new PartBox { Shape = "cylinder", Size = new Vector3(0.6f, 0.6f, 0.9f), Segments = 14 });
    private static readonly ushort CrateShape = PartShapes.For(new PartBox { Shape = "bevel", Size = new Vector3(0.6f, 0.6f, 0.6f), Radius = 0.08f });

    /// <summary>The piece a family is drawn as, or false for a family that keeps the mound (ore, powder, blocks, crystals).</summary>
    private static bool StockOf(ResourceShape kind, out StockPiece piece)
    {
        piece = kind switch
        {
            ResourceShape.Ingot or ResourceShape.Coil => new StockPiece(new Vector3(0.4f, 0.15f, 0.1f), IngotShape, false, false, 1f),
            ResourceShape.Beam => new StockPiece(new Vector3(1.2f, 0.2f, 0.2f), 0, false, false, 0.82f), // (steel: billets)
            ResourceShape.Sheet => new StockPiece(new Vector3(2.4f, 1.2f, 0.03f), 0, true, false, 1f, OnEdge: true), // (glass, laminate: panes on edge in leaning packs)
            ResourceShape.Board => new StockPiece(new Vector3(0.5f, 0.35f, 0.025f), 0, true, false, 1f),
            ResourceShape.Plank => new StockPiece(new Vector3(2f, 0.25f, 0.06f), 0, false, false, 1f),
            ResourceShape.Log => new StockPiece(new Vector3(2f, 0.35f, 0.35f), LogShape, false, true, 1f),
            ResourceShape.Roll => new StockPiece(new Vector3(0.8f, 0.6f, 0.6f), BaleShape, false, true, 1f),
            ResourceShape.Crate => new StockPiece(new Vector3(0.6f, 0.6f, 0.6f), CrateShape, false, false, 1f),
            ResourceShape.Drum or ResourceShape.Gas => new StockPiece(new Vector3(0.6f, 0.6f, 0.9f), DrumShape, false, false, 1f),
            _ => default,
        };
        return piece.Size != Vector3.Zero;
    }

    /// <summary>
    /// A refined material's fill box (body frame, up y) as stacked stock: false when its family keeps the mound or it is far off (the
    /// caller draws the mound or the box). <paramref name="n"/>: draws.
    /// </summary>
    private static bool DrawStock(Renderer gfx, Vector3 fc, Vector3 fh, Vector3 colour, ResourceShape kind, in Matrix4x4 frame, out int n)
    {
        n = 0;
        if (!StockOf(kind, out var pc))
            return false;
        if (Hud.Camera.Valid && Vector3.DistanceSquared(Vector3.Transform(fc, frame), Hud.Camera.Eye) > StockFar * StockFar)
            return false;
        colour *= pc.Tint;
        if (pc.OnEdge && fh.Y > 0.1f)
        {
            n = DrawPanes(gfx, fc, fh, colour, frame);
            return true;
        }
        // The long way of the box takes the pieces' length; the piece grows so no more than the caps lie along a side, and shrinks to fit.
        var alongX = fh.X >= fh.Z;
        var (len, wid) = alongX ? (fh.X * 2, fh.Z * 2) : (fh.Z * 2, fh.X * 2);
        len *= 1 - StockMargin; // (the stock spreads to the walls less a margin, so the floor is covered and the height carries the fill)
        wid *= 1 - StockMargin;
        var k = MathF.Max(1, MathF.Max(len / (pc.Size.X * StockAlong), wid / (pc.Size.Y * StockAcross)));
        k = MathF.Min(k, MathF.Min(len / pc.Size.X, wid / pc.Size.Y) / 1.08f); // (a piece and its gap fit the box)
        var piece = pc.Size * k;
        var na = Math.Clamp((int)(len / (piece.X * 1.08f)), 1, StockAlong);
        var nb = Math.Clamp((int)(wid / (piece.Y * 1.08f)), 1, StockAcross);
        var cross = !pc.Sheet && piece.X * 1.08f <= wid && piece.X > piece.Y * 1.5f; // (crossed layers where a piece fits the short way too)
        var height = fh.Y * 2;
        var t = piece.Z;
        var layers = height / t;
        var full = (int)layers;
        var part = layers - full;
        var floor = fc.Y - fh.Y;
        var drawnFull = pc.Sheet ? Math.Min(full, SheetLayers) : Math.Min(full, 1); // the top layers drawn piece by piece
        var core = (full - drawnFull) * t;
        if (core > 0.005f)
        {
            // The layers below, as one block a little in from the box's sides and a shade darker (their gaps in shadow).
            var ch = new Vector3(fh.X * (1 - StockMargin) + 0.01f, core * 0.5f, fh.Z * (1 - StockMargin) + 0.01f); // (just past the pieces' outer edges)
            gfx.Draw(Matrix4x4.CreateScale(ch * 2) * Matrix4x4.CreateTranslation(new Vector3(fc.X, floor + core * 0.5f, fc.Z)) * frame, colour * 0.88f, 1f, mode: 0);
            n++;
        }
        var turn = alongX ? Matrix4x4.Identity : Matrix4x4.CreateRotationY(MathF.PI / 2);
        for (var l = 0; l < drawnFull + (part > 0.02f ? 1 : 0); l++)
        {
            var layer = full - drawnFull + l;
            var y = floor + layer * t + 0.002f; // (2 mm over the layer below: no shared face)
            var count = layer < full ? na * nb : Math.Max(1, (int)MathF.Ceiling(part * na * nb));
            if (pc.Sheet)
            {
                // A sheet stack: one sheet a layer over the whole box, each a little off the last so the edges show.
                var off = new Vector3(((layer * 7) % 5 - 2) * 0.012f, 0, ((layer * 3) % 5 - 2) * 0.012f);
                var sh = new Vector3(fh.X - 0.03f - 0.02f * (layer % 2), t * 0.4f, fh.Z - 0.03f - 0.02f * ((layer + 1) % 2)); // (its edge gap: 20% of the layer; alternate sheets a little short one way)
                gfx.Draw(Matrix4x4.CreateScale(sh * 2) * Matrix4x4.CreateTranslation(new Vector3(fc.X, y + t * 0.4f, fc.Z) + off) * frame, colour * (layer % 2 == 0 ? 1f : 0.93f), 1f, mode: 0);
                n++;
                continue;
            }
            var crossed = cross && (layer & 1) == 1;
            var (ca, cb) = crossed ? (Math.Clamp((int)(wid / (piece.X * 1.08f)), 1, StockAlong), Math.Clamp((int)(len / (piece.Y * 1.08f)), 1, StockAcross)) : (na, nb);
            if (layer >= full)
                count = Math.Max(1, (int)MathF.Ceiling(part * ca * cb));
            var (spanA, spanB) = crossed ? (wid, len) : (len, wid); // (a crossed layer's pieces lie the short way)
            var lay = crossed ? Matrix4x4.CreateRotationY(MathF.PI / 2) * turn : turn;
            var cells = ca * cb;
            var step = Stride(cells);
            for (var q = 0; q < count && q < cells; q++)
            {
                var cell = layer < full ? q : q * step % cells; // (a part-built layer spread over the floor, not heaped in one corner)
                var a = cell % ca;
                var b = cell / ca;
                var local = new Vector3((a + 0.5f) * spanA / ca - spanA * 0.5f, 0, (b + 0.5f) * spanB / cb - spanB * 0.5f); // (in the layer's own axes: x along its pieces)
                var at = Vector3.Transform(local, lay) + new Vector3(fc.X, y + t * 0.5f, fc.Z);
                var tint = colour * ((a + b + layer) % 3 == 0 ? 0.92f : 1f);
                var cellA = spanA / ca / 1.08f; // (a piece fills its cell less the gap)
                var cellB = spanB / cb / 1.08f;
                var cp = new Vector3(cellA, cellB, t);
                Matrix4x4 m;
                if (pc.Shape == IngotShape)
                    m = Matrix4x4.CreateScale(cp.X, cp.Y, cp.Z) * FrontUp; // (the bar's narrow face up)
                else if (pc.Lying)
                    m = Matrix4x4.CreateScale(cp.Z, cp.Z, cp.X) * Matrix4x4.CreateRotationY(MathF.PI / 2); // (a bale or log on its side, along x)
                else if (pc.Shape == DrumShape)
                    m = Matrix4x4.CreateScale(cp.X, cp.Y, cp.Z) * FrontUp;
                else
                    m = Matrix4x4.CreateScale(cp.X, cp.Z, cp.Y);
                gfx.Draw(m * lay * Matrix4x4.CreateTranslation(at) * frame, tint, 1f, mode: 0, shape: pc.Shape);
                n++;
            }
        }
        return true;
    }
}
