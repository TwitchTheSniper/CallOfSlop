using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the rooms' glass (DesignParts.cs has the map of the files): a room's glass walls and its canopy (<see cref="DesignScene.GlassMesh"/>,
/// DesignRoomGlass.cs) an element of their own, the panes drawn see-through. Its colliders are thin hulls along the glass, one for each four by
/// four cells of a pane's grid or of a canopy's dome, so they follow the skin's curve and the room behind stays open; the frame rides
/// on them. It is welded to the band of its body there.
/// </summary>
public static partial class DesignParts
{
    private static IEnumerable<int> AddRoomGlass(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        foreach (var r in d.Rooms)
        {
            if (!r.Glass.Any)
                continue;
            var m = DesignScene.GlassMesh(d, r);
            if (m.Tris == 0)
                continue;
            var e = new Element { Id = $"wg{r.Id}", Kind = "piece", Name = "Room glass", Mesh = new LookBuilder(), Glass = true };
            // (each face lit from out of the room: the frame's outside and the glass's are seen from out, their insides from the room)
            var b = d.Box(r);
            var middle = new Vector3((float)((b[0] + b[1]) / 2), (float)((b[2] + b[3]) / 2), (float)((b[4] + b[5]) / 2));
            for (var t = 0; t < m.Tris; t++)
                e.Mesh.AddTri(m, t, Vector3.One, middle);
            e.Area = e.Mesh.Area;
            e.Kg = e.Area * GlassKgPerM2;
            HullOf(e, m.P); // (its bounds; the hulls below stand for it)
            var hulls = new List<ConvexHull>();
            var hullOf = 0;
            static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);
            // A thin slab under a patch of glass: its points and the same 3 cm in towards the room.
            void Thin(double[][][] grid, int i0, int i1, int j0, int j1)
            {
                var list = new List<Vector3>();
                for (var i = i0; i <= i1; i++)
                    for (var j = j0; j <= j1; j++)
                    {
                        var p = V(grid[i][j]);
                        var inward = middle - p;
                        list.Add(p);
                        list.Add(p + (inward.LengthSquared() > 1e-6f ? Vector3.Normalize(inward) : Vector3.Zero) * 0.03f);
                    }
                if (Extreme(list) is { } hl)
                    hulls.Add(hl);
            }
            var lay = DesignScene.GlassOnce(d, r);
            // (a big bridge glazed all round has many panes: past 12, two hulls a pane across, so the glass doesn't take the design's
            // MaxHulls from the rooms' shells, which lose theirs first)
            var step = lay.Panes.Count > 12 ? 8 : 4;
            foreach (var p in lay.Panes)
            {
                var s = p.Grid.Length - 1;
                for (var i = 0; i < s; i += step)
                    for (var j = 0; j < s; j += 4)
                        Thin(p.Grid, i, Math.Min(s, i + step), j, Math.Min(s, j + 4));
                if (hullOf == 0)
                    hullOf = p.Hull;
            }
            if (r.Glass.Canopy && DesignScene.CanopyOnce(d, r) is { Ok: true } cl && cl.Dome.Length > 1)
            {
                int nu = cl.Dome.Length - 1, nv = cl.Dome[0].Length - 1;
                for (var i = 0; i < nu; i += 4)
                    for (var j = 0; j < nv; j += 4)
                        Thin(cl.Dome, i, Math.Min(nu, i + 4), j, Math.Min(nv, j + 4));
                if (hullOf == 0)
                    hullOf = cl.Hull;
            }
            e.Hulls = [.. hulls];
            var at = els.Count;
            els.Add(e);
            var foot = (e.BoxMin.Z + e.BoxMax.Z) * 0.5f;
            var band = -1;
            foreach (var ((hull, copy), _) in st.BandOf)
                if (hull == hullOf && copy == 0 && st.BandAt(hull, copy, foot) is var bd and >= 0)
                    band = bd;
            if (band < 0)
                foreach (var ((hull, copy), _) in st.BandOf)
                    if (st.BandAt(hull, copy, foot) is var bd and >= 0)
                        band = bd;
            if (band >= 0)
                Weld(els, band, at);
            else
                Console.WriteLine($"DesignParts: room {r.Id}'s glass meets no band of a body: it is left loose");
            yield return els.Count;
        }
    }
}
