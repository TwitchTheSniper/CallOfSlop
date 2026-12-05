using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A Storage Volume holding parts drawn as stacked crates (storage brief F, Sean 2026-12-05), in place of the plain brown level: crates
/// on a grid over the fill's floor, full layers up to the level and the top layer part-filled by what is left, a gap between crates so
/// the stack reads as crates. Only what can be seen is drawn: the outer ring of each lower layer (a dark core box fills the inside), and
/// the whole top layer. Near the camera each outward crate face and each top lid carries the picture of one of the most held kinds
/// (WorldTiles: one draw per atlas page for all of them). Past <see cref="CratesFar"/> it is the old level box. Allocates nothing.
/// </summary>
public static partial class ConstructRender
{
    private const float CratesFar = 90f; // metres: past this a parts volume is its level box again
    private const float CratePictures = 28f; // ...and nearer than this its crate faces carry pictures
    private const int CrateGrid = 6, CrateLayers = 8; // at most this many crates a side, and layers
    private static readonly Vector3 CrateWood = new(0.55f, 0.43f, 0.27f), CrateCore = new(0.22f, 0.18f, 0.13f), CratePlate = new(0.86f, 0.83f, 0.74f);
    private static readonly int[] _crateTop = new int[4];

    /// <summary>A parts Storage Volume's crates (<paramref name="fc"/>, <paramref name="fh"/>: its fill in the segment frame). Returns the boxes drawn.</summary>
    private static int DrawCrates(Renderer gfx, Construct c, int part, CStore st, Vector3 fc, Vector3 fh, in Matrix4x4 frame)
    {
        if (Hud.Camera.Valid && Vector3.DistanceSquared(c.Pos, Hud.Camera.Eye) > (CratesFar + c.Radius) * (CratesFar + c.Radius))
            return DrawFill(gfx, fc, fh, ConstructStoreVolume.PartsColour, 0, false, frame);
        ref var p = ref c.Parts[part];
        // The fill's axes: y along the part's up (its sign: which way the level rises), x and z the other two in the segment frame.
        var upAxis = AxisOf(p.Rot);
        var upSign = Rot24.Apply(p.Rot, Vector3.UnitY)[upAxis] >= 0 ? 1f : -1f;
        int ax = upAxis == 0 ? 1 : 0, az = upAxis == 2 ? 1 : 2;
        Vector3 ex = Unit(ax), ey = Unit(upAxis) * upSign, ez = Unit(az);
        float sx = fh[ax] * 2, sz = fh[az] * 2, height = fh[upAxis] * 2;
        // The whole box's height (the level is a share of it): crates are sized by the box, not the level, so they don't shrink as it fills.
        ConstructStoreVolume.Usable(c, part, out var umn, out var umx);
        var full = umx[upAxis] - umn[upAxis];
        var e = MathF.Max(0.6f, MathF.Max(MathF.Max(sx, sz) / CrateGrid, full / CrateLayers));
        int nx = Math.Clamp((int)MathF.Round(sx / e), 1, CrateGrid), nz = Math.Clamp((int)MathF.Round(sz / e), 1, CrateGrid);
        var ny = Math.Clamp((int)MathF.Round(full / e), 1, CrateLayers);
        float cx = sx / nx, cz = sz / nz, cy = full / ny;
        var layersF = Math.Clamp(height / cy, 0.02f, ny);
        var fullLayers = (int)MathF.Floor(layersF + 1e-3f);
        var topCount = (int)MathF.Round((layersF - fullLayers) * nx * nz);
        if (fullLayers >= ny)
            topCount = 0;
        if (fullLayers == 0 && topCount == 0)
            topCount = 1;
        var floor = fc - ey * fh[upAxis];
        var corner = floor - ex * (sx * 0.5f) - ez * (sz * 0.5f);
        var gap = MathF.Min(0.06f, e * 0.05f);
        var drawn = 0;
        // Inside the full layers: one dark core box, so the gaps between the outer crates show shadow and not the floor through.
        if (fullLayers > 0 && nx > 2 && nz > 2)
        {
            var coreH = ex * (sx * 0.5f - cx * 0.6f) + ey * (fullLayers * cy * 0.5f - 0.02f) + ez * (sz * 0.5f - cz * 0.6f);
            gfx.Draw(Matrix4x4.CreateScale(Vector3.Abs(coreH) * 2) * Matrix4x4.CreateTranslation(floor + ey * (fullLayers * cy * 0.5f)) * frame, CrateCore, 1f, mode: 0);
            drawn++;
        }
        var pictures = Hud.Camera.Valid && WorldTiles.Open && Vector3.DistanceSquared(c.Pos, Hud.Camera.Eye) < (CratePictures + c.Radius) * (CratePictures + c.Radius);
        var kinds = pictures ? TopKinds(st) : 0;
        var half = new Vector3(cx - gap, cy - gap, cz - gap) * 0.5f;
        for (var y = 0; y < fullLayers + (topCount > 0 ? 1 : 0); y++)
        {
            var top = y == fullLayers - 1 && topCount == 0 || y == fullLayers;
            var count = y == fullLayers ? topCount : nx * nz;
            for (var k = 0; k < count; k++)
            {
                // The top layer fills row by row from the -x, -z corner, so a part-filled layer reads as crates set down in order.
                int ix = k % nx, iz = k / nx;
                var ring = ix == 0 || iz == 0 || ix == nx - 1 || iz == nz - 1;
                if (!top && !ring)
                    continue;
                var mid = corner + ex * ((ix + 0.5f) * cx) + ey * ((y + 0.5f) * cy) + ez * ((iz + 0.5f) * cz);
                var hash = (ix * 73856093) ^ (y * 19349663) ^ (iz * 83492791);
                var tone = 0.82f + 0.18f * ((hash >> 4 & 7) / 7f);
                var size = Vector3.Abs(ex * half.X + ey * half.Y + ez * half.Z) * 2;
                gfx.Draw(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(mid) * frame, CrateWood * tone, 1f, mode: 0);
                drawn++;
                if (kinds == 0)
                    continue;
                var kind = st.KindDef![_crateTop[(int)((uint)hash % (uint)kinds)]];
                var label = MathF.Min(half.X, MathF.Min(half.Y, half.Z)) * 0.62f;
                if (top)
                    CrateFace(kind, mid, ey, ex, half.Y, label, frame);
                if (ix == 0)
                    CrateFace(kind, mid, -ex, ey, half.X, label, frame);
                if (ix == nx - 1)
                    CrateFace(kind, mid, ex, ey, half.X, label, frame);
                if (iz == 0)
                    CrateFace(kind, mid, -ez, ey, half.Z, label, frame);
                if (iz == nz - 1)
                    CrateFace(kind, mid, ez, ey, half.Z, label, frame);
            }
        }
        return drawn;
    }

    private static Vector3 Unit(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;

    /// <summary>A crate face's label: a pale plate with a kind's picture on it, a few mm out from the face (segment frame in, render frame out).</summary>
    private static void CrateFace(ushort kind, Vector3 mid, Vector3 normal, Vector3 up, float out_, float size, in Matrix4x4 frame)
    {
        var right = Vector3.Cross(up, normal);
        var at = mid + normal * (out_ + 0.003f);
        var centre = Vector3.Transform(at, frame);
        var r = Vector3.TransformNormal(right * size, frame);
        var u = Vector3.TransformNormal(up * size, frame);
        WorldTiles.QueueSolid(centre, r, u, CratePlate);
        WorldTiles.QueuePart(kind, Vector3.Transform(at + normal * 0.002f, frame), r * 0.9f, u * 0.9f);
    }

    /// <summary>The store's most held kinds (up to four), their indices in <see cref="_crateTop"/>; how many.</summary>
    private static int TopKinds(CStore st)
    {
        var n = 0;
        for (var k = 0; k < st.KindN; k++)
        {
            int at;
            if (n < _crateTop.Length)
                at = n++;
            else if (st.KindCount![k] > st.KindCount[_crateTop[^1]])
                at = _crateTop.Length - 1; // (beats the last of a full list: it takes the last place)
            else
                continue;
            _crateTop[at] = k;
            for (var j = at; j > 0 && st.KindCount![_crateTop[j]] > st.KindCount[_crateTop[j - 1]]; j--)
                (_crateTop[j], _crateTop[j - 1]) = (_crateTop[j - 1], _crateTop[j]);
        }
        return n;
    }
}
