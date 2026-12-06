using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, engine shrouds (Sean, 2026-12-06; <see cref="DesignShrouds"/>): a socketed engine's shroud is an element of its own, drawn
/// as the designer draws it (on its plate as tilted, in the ship's frame), welded to the hull band under the engine, not to the engine: so
/// it stays on the ship when the engine module is ejected or pulled. It collides as a ring of arcs that keep out of the clear hole, and
/// weighs its area at the skin's mass a square metre (one plate: the shell is drawn inside and out).
/// </summary>
public static partial class DesignParts
{
    /// <summary>A copy's shroud (<paramref name="w"/> its place, its own or a mirror's), welded to band <paramref name="band"/> (or, with none, the engine's own element).</summary>
    private static void ShroudElement(ShipDesign d, HullBody h, Piece p, DesignScene.Place w, List<Element> els, int engine, int band)
    {
        if (!DesignShrouds.Has(p))
            return;
        if (DesignShrouds.PetalsOf(d, h, p, w) is { } pe)
            els[engine].Petals = new PartPetals(V(pe.O), Vector3.Normalize(V(pe.A)), Vector3.Normalize(V(pe.U)), (float)pe.D, (float)pe.L,
                new Vector3(pe.Colour.Item1, pe.Colour.Item2, pe.Colour.Item3) / 255f); // (its petals, drawn as the engine runs: ConstructRender.DrawPetals)
        var m = new DesignMesh();
        DesignShrouds.Draw(d, h, p, w, m, petals: false);
        if (m.Tris == 0)
            return;
        var e = new Element { Id = els[engine].Id + ".shroud", Kind = "piece", Name = p.Kind + " shroud", Mesh = new LookBuilder() };
        for (var tr = 0; tr < m.Tris; tr++)
            e.Mesh.AddTri(m, tr, Vector3.One, new Vector3(float.NaN), false, zup: d.Stacked);
        (e.BoxMin, e.BoxMax) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var i = 0; i + 2 < m.P.Count; i += 3)
        {
            var v = new Vector3((float)m.P[i], (float)m.P[i + 1], (float)m.P[i + 2]);
            (e.BoxMin, e.BoxMax) = (Vector3.Min(e.BoxMin, v), Vector3.Max(e.BoxMax, v));
        }
        var hulls = new List<ConvexHull>();
        Span<Vector3> pts = stackalloc Vector3[8];
        foreach (var arc in DesignShrouds.Hulls(d, h, p, w))
        {
            for (var k = 0; k < 8 && k < arc.Count; k++)
                pts[k] = V(arc[k]);
            if (ConvexHull.Of(pts[..Math.Min(8, arc.Count)]) is { } hull)
                hulls.Add(hull);
        }
        e.Hulls = [.. hulls];
        e.NoCollider = hulls.Count == 0;
        e.Area = e.Mesh.Area;
        e.Kg = MathF.Max(1f, e.Area * 0.5f * SkinKgPerM2);
        els.Add(e);
        Weld(els, band >= 0 ? band : engine, els.Count - 1);
    }
}
