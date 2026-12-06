using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Building Designer's yard (UiBuildingDesigner.cs): the building in 3D through the Ship Designer's renderer, an orbit camera,
/// and the mouse on the storey being drawn on (rooms, Solids, doorways, stairs and ladders, and the picked room's handles).
/// </summary>
public sealed partial class Ui
{
    private sealed class BdDragState
    {
        public string Kind = ""; // orbit, pan, draw, move, size, door
        public float2 Mouse;
        public Vector2 Start, Now; // plan points (x, z) on the storey's floor
        public double[] Was = []; // the dragged thing's box as it was (x0, x1, z0, z1), or a door's At
        public int Side;
        public bool Moved;
    }

    private BdDragState? _bdDrag;
    private bool _bdFramePending;
    private (float Yaw, float Pitch, float Dist, Vector3? At)? _bdTestView;
    private Vector3 _bdTarget = new(0, 2, 0);
    private float _bdYaw = 0.7f, _bdPitch = 0.55f, _bdDist = 40;
    private Matrix4x4 _bdView, _bdProj;
    private float2 _bdYardMin, _bdYardMax;
    private DesignGeo? _bdGeoSolid, _bdGeoPieces, _bdGeoGlass, _bdGeoJoints, _bdGeoGround, _bdGeoGrid, _bdGeoOver, _bdGeoOverLines, _bdGeoTint;
    private string _bdOverKey = "";

    private Vector3 BdEye => _bdTarget + new Vector3(MathF.Cos(_bdPitch) * MathF.Sin(_bdYaw), MathF.Sin(_bdPitch), MathF.Cos(_bdPitch) * MathF.Cos(_bdYaw)) * _bdDist;

    private void BdFree(ref DesignGeo? g)
    {
        if (g != null)
            ShipDesignerRenderer.Free(g);
        g = null;
    }

    /// <summary>The building's meshes made again (its solids changed).</summary>
    private void BdMeshes()
    {
        BdFree(ref _bdGeoSolid);
        BdFree(ref _bdGeoPieces);
        BdFree(ref _bdGeoGlass);
        BdFree(ref _bdGeoJoints);
        if (_bdSolids == null)
            return;
        _bdGeoSolid = BuildingMesh.Solid(_bdSolids);
        _bdGeoPieces = BuildingMesh.Pieces(_bdSolids, false);
        _bdGeoGlass = BuildingMesh.Pieces(_bdSolids, true);
        _bdGeoJoints = BuildingMesh.Joints(_bdSolids);
        _bdOverKey = "";
    }

    private void BdFrame()
    {
        var s = _bdWhole ?? _bdSolids;
        if (s == null || s.Nx == 0)
        {
            (_bdTarget, _bdDist) = (new Vector3(0, 1, 0), 30);
            return;
        }
        var lo = new Vector3((float)s.Xs[0], (float)Math.Max(s.Ys[0], -2), (float)s.Zs[0]);
        var hi = new Vector3((float)s.Xs[^1], (float)s.Ys[^1], (float)s.Zs[^1]);
        foreach (var p in s.Prisms)
            foreach (var v in p.P)
                hi.Y = MathF.Max(hi.Y, (float)v.Y);
        _bdTarget = (lo + hi) / 2;
        _bdDist = MathF.Max(8, (hi - lo).Length() * 1.15f);
    }

    private void BdTopView()
    {
        _bdPitch = 1.45f;
        _bdYaw = 0;
        BdFrame();
    }

    private void BdDragCancel()
    {
        if (_bdDrag is { Kind: "move" or "size" or "door" })
        {
            _bd = BuildingDesign.FromJson(_bdLast); // (back as it was before the drag)
            BdChanged();
        }
        _bdDrag = null;
    }

    private (Vector3 O, Vector3 D) BdRay(float2 mouse)
    {
        var w = MathF.Max(1, _bdYardMax.X - _bdYardMin.X);
        var h = MathF.Max(1, _bdYardMax.Y - _bdYardMin.Y);
        var nx = (mouse.X - _bdYardMin.X) / w * 2 - 1;
        var ny = -((mouse.Y - _bdYardMin.Y) / h * 2 - 1);
        Matrix4x4.Invert(_bdView * _bdProj, out var inv);
        var a = Vector4.Transform(new Vector4(nx, ny, 0, 1), inv);
        var b = Vector4.Transform(new Vector4(nx, ny, 1, 1), inv);
        var p0 = new Vector3(a.X, a.Y, a.Z) / a.W;
        var p1 = new Vector3(b.X, b.Y, b.Z) / b.W;
        return (p0, Vector3.Normalize(p1 - p0));
    }

    /// <summary>Where the mouse's ray meets the storey's floor, on plan (x, z); null when it points away from it.</summary>
    private Vector2? BdPlan(float2 mouse)
    {
        var (o, d) = BdRay(mouse);
        var y = (float)_bd.Floor(_bdStorey);
        if (MathF.Abs(d.Y) < 1e-5f)
            return null;
        var t = (y - o.Y) / d.Y;
        if (t <= 0)
            return null;
        var p = o + d * t;
        return new Vector2(p.X, p.Z);
    }

    private float2? BdScreen(Vector3 p)
    {
        var c = Vector4.Transform(new Vector4(p, 1), _bdView * _bdProj);
        if (c.W <= 1e-4f)
            return null;
        return new float2(_bdYardMin.X + (c.X / c.W * 0.5f + 0.5f) * (_bdYardMax.X - _bdYardMin.X), _bdYardMin.Y + (0.5f - c.Y / c.W * 0.5f) * (_bdYardMax.Y - _bdYardMin.Y));
    }

    /// <summary>A plan value snapped, then onto a neighbour's wall line when it is near one (so two rooms drawn side by side share a wall).</summary>
    private double BdSnapEdge(double v, bool alongX, int self, int sign)
    {
        var s = _bd.SnapTo(v);
        var best = 0.35;
        var to = s;
        foreach (var r in _bd.RoomsOn(_bdStorey))
        {
            if (r.Id == self)
                continue;
            // A new edge facing this room from its low side lands a wall's thickness off its face, and the same from its high side.
            double lo = alongX ? r.X0 - r.Wall(0).Thick : r.Z0 - r.Wall(2).Thick, hi = alongX ? r.X1 + r.Wall(1).Thick : r.Z1 + r.Wall(3).Thick;
            double faceLo = alongX ? r.X0 : r.Z0, faceHi = alongX ? r.X1 : r.Z1;
            foreach (var c in sign > 0 ? (ReadOnlySpan<double>)[lo, faceLo, faceHi] : [hi, faceHi, faceLo])
                if (Math.Abs(v - c) < best)
                    (best, to) = (Math.Abs(v - c), c);
        }
        return to;
    }

    /// <summary>What is on the storey's floor at a plan point: a door, a riser, a room's handle, a room, a wall, a Solid.</summary>
    private (string Kind, int Id, int Side) BdHit(Vector2 p)
    {
        var y = _bdStorey;
        var grab = MathF.Max(0.3f, _bdDist * 0.012f);
        if (_bdSel == "room" && _bd.Room(_bdSelId) is { } sr && sr.Storey <= y && sr.Top >= y)
            for (var side = 0; side < 4; side++)
            {
                var (hx, hz) = BdHandle(sr, side);
                if (Vector2.Distance(p, new Vector2((float)hx, (float)hz)) < grab)
                    return ("handle", sr.Id, side);
            }
        foreach (var x in _bd.Doors)
        {
            if (x.Storey != y || _bd.Room(x.Room) is not { } r)
                continue;
            var t = r.Wall(x.Side).Thick;
            var (ax, sg) = BuildingSolids.Out(x.Side);
            var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
            double across = ax == 0 ? p.X : p.Y, along = ax == 0 ? p.Y : p.X;
            if ((across - face) * sg > -0.3 && (across - face) * sg < t + 0.3 && Math.Abs(along - x.At) < Math.Max(0.2, x.CutW / 2))
                return ("door", x.Id, 0);
        }
        foreach (var k in _bd.Risers)
        {
            if (k.Storey != y)
                continue;
            var (x0, x1, z0, z1) = k.Footprint(_bd);
            if (p.X >= x0 && p.X <= x1 && p.Y >= z0 && p.Y <= z1)
                return ("riser", k.Id, 0);
        }
        // (a roof ring is picked on its room's top storey only, so the room under it still moves from its middle on the others)
        foreach (var g in _bd.Rings)
            if (_bd.Room(g.Room) is { } gr && gr.Top == y && Vector2.Distance(p, new Vector2((float)g.X, (float)g.Z)) < g.D / 2)
                return ("ring", g.Id, 0);
        foreach (var r in _bd.RoomsOn(y))
            if (r.Contains(p.X, p.Y))
                return ("room", r.Id, 0);
        foreach (var r in _bd.RoomsOn(y))
            for (var side = 0; side < 4; side++)
            {
                var t = r.Wall(side).Thick;
                var (ax, sg) = BuildingSolids.Out(side);
                var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
                double across = ax == 0 ? p.X : p.Y, along = ax == 0 ? p.Y : p.X;
                double a0 = ax == 0 ? r.Z0 : r.X0, a1 = ax == 0 ? r.Z1 : r.X1;
                if ((across - face) * sg >= 0 && (across - face) * sg <= t && along >= a0 && along <= a1)
                    return ("wall", r.Id, side);
            }
        foreach (var s in _bd.Solids)
            if (s.Storey == y && p.X >= s.X0 && p.X <= s.X1 && p.Y >= s.Z0 && p.Y <= s.Z1)
                return ("solid", s.Id, 0);
        return ("", 0, 0);
    }

    /// <summary>A room's side handle: on its floor, in the middle of that side, just inside.</summary>
    private static (double X, double Z) BdHandle(BdRoom r, int side) => side switch
    {
        0 => (r.X0, (r.Z0 + r.Z1) / 2),
        1 => (r.X1, (r.Z0 + r.Z1) / 2),
        2 => ((r.X0 + r.X1) / 2, r.Z0),
        _ => ((r.X0 + r.X1) / 2, r.Z1),
    };

    private void BdYard(float2 min, float2 max)
    {
        _bdYardMin = min;
        _bdYardMax = max;
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        if (_bdFramePending)
        {
            _bdFramePending = false;
            BdFrame();
            if (_bdTestView is { } tv)
                {
                (_bdYaw, _bdPitch, _bdDist, _bdTestView) = (tv.Yaw, tv.Pitch, tv.Dist, null);
                if (tv.At is { } at)
                    _bdTarget = at;
            }
        }
        var aspect = MathF.Max(1, max.X - min.X) / MathF.Max(1, max.Y - min.Y);
        _bdView = Matrix4x4.CreateLookAt(BdEye, _bdTarget, Vector3.UnitY);
        _bdProj = Matrix4x4.CreatePerspectiveFieldOfView(45 * MathF.PI / 180, aspect, 0.2f, 3000f);

        var inYard = mouse.X >= min.X && mouse.X < max.X && mouse.Y >= min.Y && mouse.Y < max.Y;
        var free = inYard && !ImGui.IsAnyItemHovered() && !ImGui.IsAnyItemActive() && !ImGui.IsPopupOpen(""u8, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        var plan = BdPlan(mouse);
        if (free)
        {
            if (io.MouseWheel != 0)
                _bdDist = Math.Clamp(_bdDist * MathF.Pow(0.9f, io.MouseWheel), 3, 600);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Middle))
                _bdDrag = new BdDragState { Kind = "orbit", Mouse = mouse };
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                _bdDrag = new BdDragState { Kind = "pan", Mouse = mouse };
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                BdPress(mouse, plan);
        }
        if (_bdDrag != null)
            BdDragFrame(io, mouse, plan);

        BdOverlay(plan);
        var objs = new List<DesignObj>();
        _bdGeoGround ??= BdGround();
        _bdGeoGrid ??= BdGrid();
        // (the ground hides the footings and the storeys under it, unless one of those is the storey drawn on or the eye is under it)
        var under = _bd.Floor(_bdStorey) < -0.01 || BdEye.Y < 0;
        objs.Add(under
            ? new DesignObj { Geo = _bdGeoGround, VertexColours = true, Transparent = true, Alpha = 0.45f, Unlit = true, DepthWrite = false, Order = 5 }
            : new DesignObj { Geo = _bdGeoGround, VertexColours = true, Unlit = true, Order = 3 });
        objs.Add(new DesignObj { Geo = _bdGeoGrid, VertexColours = true, Unlit = true, Order = 4 });
        if (_bdGeoSolid != null)
            objs.Add(new DesignObj { Geo = _bdGeoSolid, VertexColours = true, Rough = 0.9f });
        if (_bdGeoPieces != null)
            objs.Add(new DesignObj { Geo = _bdGeoPieces, VertexColours = true, Rough = 0.5f });
        if (_bdGeoGlass != null)
            objs.Add(new DesignObj { Geo = _bdGeoGlass, VertexColours = true, Transparent = true, Alpha = 0.35f, DepthWrite = false, Order = 6 });
        if (_bdJoints && _bdGeoJoints != null)
            objs.Add(new DesignObj { Geo = _bdGeoJoints, VertexColours = true, Unlit = true, Order = 1 });
        if (_bdGeoTint != null)
            objs.Add(new DesignObj { Geo = _bdGeoTint, VertexColours = true, Unlit = true, Transparent = true, DepthWrite = false, Order = 6 });
        if (_bdGeoOver != null)
            objs.Add(new DesignObj { Geo = _bdGeoOver, VertexColours = true, Unlit = true, Order = 2 });
        if (_bdGeoOverLines != null)
            objs.Add(new DesignObj { Geo = _bdGeoOverLines, VertexColours = true, Unlit = true, DepthTest = false, Order = 7 });
        ShipDesignerRenderer.Cut = null; // (the Ship Designer's Room view cut and near box are its own: a stale one would clip the building)
        ShipDesignerRenderer.Near = null;
        BuildingYardFrame = new ShipDesignerFrame(min, max, objs, _bdView, _bdProj, BdEye);

        var dl = ImGui.GetWindowDrawList();
        BdLabels(dl);
        BdFoot(dl, min, max);
        if (_bdToast.Length > 0 && _bdNow < _bdToastUntil)
        {
            var sz = ImGui.CalcTextSize(_bdToast);
            var tp = new float2((min.X + max.X) / 2 - sz.X / 2, min.Y + 14 * _scale);
            var t0 = tp - new float2(12 * _scale, 8 * _scale);
            var t1 = tp + sz + new float2(12 * _scale, 8 * _scale);
            ImDrawListExtensions.AddRectFilled(dl, in t0, in t1, new ImColor8(38, 50, 58, 240), 4 * _scale, default);
            ImDrawListExtensions.AddText(dl, in tp, new ImColor8(242, 245, 247, 255), _bdToast);
        }
        var tip = BdTools.First(t => t.Tool == _bdTool).Tip;
        var tipAt = new float2(min.X + 12 * _scale, max.Y - 54 * _scale);
        ImDrawListExtensions.AddText(dl, in tipAt, new ImColor8(170, 184, 194, 255), $"{BdTools.First(t => t.Tool == _bdTool).Name} on {BdStoreyName(_bdStorey)} (PgUp/PgDn): {tip}");
    }

    private void BdPress(float2 mouse, Vector2? plan)
    {
        if (plan is not { } p)
        {
            _bdDrag = new BdDragState { Kind = "orbit", Mouse = mouse };
            return;
        }
        switch (_bdTool)
        {
            case BdTool.Room or BdTool.Solid:
                _bdDrag = new BdDragState { Kind = "draw", Mouse = mouse, Start = p, Now = p };
                return;
            case BdTool.Door:
            {
                var (kind, id, side) = BdHit(p);
                if (kind != "wall" || _bd.Room(id) is not { } r)
                {
                    BdSay("Click a wall (the band round a room) to cut the opening through it.");
                    return;
                }
                var along = side < 2 ? p.Y : p.X;
                double lo = side < 2 ? r.Z0 : r.X0, hi = side < 2 ? r.Z1 : r.X1;
                var x = new BdDoor { Id = _bd.NewId(), Room = r.Id, Side = side, Storey = _bdStorey };
                x.Preset(_bdOpenKind);
                x.W = Math.Min(x.W, Math.Max(BdDoor.Limits(x.Kind).W0, hi - lo - (x.CutW - x.W)));
                x.Clamp(_bd);
                x.At = Math.Clamp(Math.Round(along / 0.25) * 0.25, lo + x.CutW / 2, Math.Max(lo + x.CutW / 2, hi - x.CutW / 2));
                _bd.Doors.Add(x);
                BdCommit();
                BdSelect("door", x.Id);
                return;
            }
            case BdTool.Ring:
            {
                var (kind, id, _) = BdHit(p);
                if (kind != "room" || _bd.Room(id) is not { } r)
                {
                    BdSay("Click a room: the ring goes in its roof.");
                    return;
                }
                if (r.Roof is not ("Flat" or "Thrown slab"))
                {
                    BdSay("A turret ring goes in a flat roof or a thrown slab: set the room's roof first.");
                    return;
                }
                var g = new BdRing { Id = _bd.NewId(), Room = r.Id, X = _bd.SnapTo(p.X), Z = _bd.SnapTo(p.Y), D = Math.Clamp(Math.Floor(Math.Min(r.W, r.L) * 10) / 10 - 0.4, BdRing.MinD, 3) };
                g.X = Math.Clamp(g.X, r.X0 + g.D / 2, Math.Max(r.X0 + g.D / 2, r.X1 - g.D / 2));
                g.Z = Math.Clamp(g.Z, r.Z0 + g.D / 2, Math.Max(r.Z0 + g.D / 2, r.Z1 - g.D / 2));
                _bd.Rings.Add(g);
                BdCommit();
                BdSelect("ring", g.Id);
                _bdTool = BdTool.Select;
                return;
            }
            case BdTool.Stair or BdTool.Ladder:
            {
                if (_bdStorey + 1 >= _bd.Storeys.Count)
                {
                    BdSay("There is no storey over this one: add one first (Storeys, Add over).");
                    return;
                }
                var k = new BdRiser { Id = _bd.NewId(), Kind = _bdTool == BdTool.Stair ? "Stair" : "Ladder", Storey = _bdStorey, X = _bd.SnapTo(p.X), Z = _bd.SnapTo(p.Y), Dir = 1 };
                _bd.Risers.Add(k);
                BdCommit();
                BdSelect("riser", k.Id);
                _bdTool = BdTool.Select;
                return;
            }
        }
        // Select: a handle sizes, a room or a Solid moves, a door slides; else the view turns.
        var hit = BdHit(p);
        switch (hit.Kind)
        {
            case "handle" when _bd.Room(hit.Id) is { } r:
                _bdDrag = new BdDragState { Kind = "size", Mouse = mouse, Start = p, Now = p, Side = hit.Side, Was = [r.X0, r.X1, r.Z0, r.Z1] };
                return;
            case "room" when _bd.Room(hit.Id) is { } r:
                BdSelect("room", r.Id);
                _bdDrag = new BdDragState { Kind = "move", Mouse = mouse, Start = p, Now = p, Was = [r.X0, r.X1, r.Z0, r.Z1] };
                return;
            case "solid" when _bd.Solid(hit.Id) is { } s:
                BdSelect("solid", s.Id);
                _bdDrag = new BdDragState { Kind = "move", Mouse = mouse, Start = p, Now = p, Was = [s.X0, s.X1, s.Z0, s.Z1] };
                return;
            case "door" when _bd.Door(hit.Id) is { } x:
                BdSelect("door", x.Id);
                _bdDrag = new BdDragState { Kind = "door", Mouse = mouse, Start = p, Now = p, Was = [x.At] };
                return;
            case "ring" when _bd.Ring(hit.Id) is { } gg:
                BdSelect("ring", gg.Id);
                return;
            case "riser" when _bd.Riser(hit.Id) is { } k:
                BdSelect("riser", k.Id);
                _bdDrag = new BdDragState { Kind = "move", Mouse = mouse, Start = p, Now = p, Was = [k.X, k.X, k.Z, k.Z] };
                return;
            case "wall":
                BdSelect("wall", hit.Id, hit.Side);
                return;
        }
        _bdDrag = new BdDragState { Kind = "orbit", Mouse = mouse, Start = p };
    }

    private void BdDragFrame(ImGuiIOPtr io, float2 mouse, Vector2? plan)
    {
        var g = _bdDrag!;
        var button = g.Kind == "orbit" && ImGui.IsMouseDown(ImGuiMouseButton.Middle) ? ImGuiMouseButton.Middle : g.Kind == "pan" ? ImGuiMouseButton.Right : ImGuiMouseButton.Left;
        var delta = mouse - g.Mouse;
        if (MathF.Abs(delta.X) + MathF.Abs(delta.Y) > 3)
            g.Moved = true;
        switch (g.Kind)
        {
            case "orbit":
                _bdYaw -= io.MouseDelta.X * 0.006f;
                _bdPitch = Math.Clamp(_bdPitch + io.MouseDelta.Y * 0.006f, -0.2f, 1.53f);
                break;
            case "pan":
            {
                var right = Vector3.Normalize(Vector3.Cross(_bdTarget - BdEye, Vector3.UnitY));
                var up = Vector3.Normalize(Vector3.Cross(right, _bdTarget - BdEye));
                var k = _bdDist * 0.0016f;
                _bdTarget += (-right * io.MouseDelta.X + up * io.MouseDelta.Y) * k;
                break;
            }
            default:
                if (plan is { } p)
                    g.Now = p;
                BdDragApply(g);
                break;
        }
        if (ImGui.IsMouseDown(button))
            return;
        // Released.
        _bdDrag = null;
        switch (g.Kind)
        {
            case "orbit" when !g.Moved && _bdTool == BdTool.Select:
                _bdSel = null; // (a click on empty ground puts the pick down)
                break;
            case "draw":
                BdDrawDone(g);
                break;
            case "move" or "size" or "door":
                BdCommit();
                break;
        }
    }

    /// <summary>A drag's step on the design (live: the solids are made again; undo takes the whole drag back as one).</summary>
    private void BdDragApply(BdDragState g)
    {
        var dx = _bd.SnapTo(g.Now.X - g.Start.X);
        var dz = _bd.SnapTo(g.Now.Y - g.Start.Y);
        switch (g.Kind)
        {
            case "move" when _bdSel == "room" && _bd.Room(_bdSelId) is { } r:
            {
                var (ox, oz) = (r.X0, r.Z0);
                // (the room's low corner snaps onto a neighbour's wall line, as a drawn edge does)
                var nx0 = BdSnapEdge(g.Was[0] + (g.Now.X - g.Start.X), true, r.Id, 1);
                var nz0 = BdSnapEdge(g.Was[2] + (g.Now.Y - g.Start.Y), false, r.Id, 1);
                var nx1 = BdSnapEdge(g.Was[1] + (g.Now.X - g.Start.X), true, r.Id, -1);
                var nz1 = BdSnapEdge(g.Was[3] + (g.Now.Y - g.Start.Y), false, r.Id, -1);
                // (whichever end snapped closer leads)
                var mx = Math.Abs(nx0 - (g.Was[0] + dx)) <= Math.Abs(nx1 - (g.Was[1] + dx)) ? nx0 - g.Was[0] : nx1 - g.Was[1];
                var mz = Math.Abs(nz0 - (g.Was[2] + dz)) <= Math.Abs(nz1 - (g.Was[3] + dz)) ? nz0 - g.Was[2] : nz1 - g.Was[3];
                (r.X0, r.X1, r.Z0, r.Z1) = (g.Was[0] + mx, g.Was[1] + mx, g.Was[2] + mz, g.Was[3] + mz);
                double sx = r.X0 - ox, sz = r.Z0 - oz;
                if (sx == 0 && sz == 0)
                    return;
                foreach (var x in _bd.Doors)
                    if (x.Room == r.Id)
                        x.At += x.Side < 2 ? sz : sx;
                foreach (var gg in _bd.Rings)
                    if (gg.Room == r.Id)
                        (gg.X, gg.Z) = (gg.X + sx, gg.Z + sz);
                foreach (var k in _bd.Risers)
                    if (k.Storey >= r.Storey && k.Storey <= r.Top && k.X >= ox - 1e-6 && k.X <= ox + r.W + 1e-6 && k.Z >= oz - 1e-6 && k.Z <= oz + r.L + 1e-6)
                        (k.X, k.Z) = (k.X + sx, k.Z + sz);
                BdChanged();
                return;
            }
            case "move" when _bdSel == "solid" && _bd.Solid(_bdSelId) is { } s:
                (s.X0, s.X1, s.Z0, s.Z1) = (g.Was[0] + dx, g.Was[1] + dx, g.Was[2] + dz, g.Was[3] + dz);
                BdChanged();
                return;
            case "move" when _bdSel == "riser" && _bd.Riser(_bdSelId) is { } k:
                (k.X, k.Z) = (_bd.SnapTo(g.Was[0] + (g.Now.X - g.Start.X)), _bd.SnapTo(g.Was[2] + (g.Now.Y - g.Start.Y)));
                BdChanged();
                return;
            case "size" when _bd.Room(_bdSelId) is { } r:
            {
                switch (g.Side)
                {
                    case 0: r.X0 = Math.Min(BdSnapEdge(g.Was[0] + (g.Now.X - g.Start.X), true, r.Id, -1), r.X1 - BdRoom.MinSize); break;
                    case 1: r.X1 = Math.Max(BdSnapEdge(g.Was[1] + (g.Now.X - g.Start.X), true, r.Id, 1), r.X0 + BdRoom.MinSize); break;
                    case 2: r.Z0 = Math.Min(BdSnapEdge(g.Was[2] + (g.Now.Y - g.Start.Y), false, r.Id, -1), r.Z1 - BdRoom.MinSize); break;
                    default: r.Z1 = Math.Max(BdSnapEdge(g.Was[3] + (g.Now.Y - g.Start.Y), false, r.Id, 1), r.Z0 + BdRoom.MinSize); break;
                }
                BdChanged();
                return;
            }
            case "door" when _bd.Door(_bdSelId) is { } x && _bd.Room(x.Room) is { } r:
            {
                double lo = x.Side < 2 ? r.Z0 : r.X0, hi = x.Side < 2 ? r.Z1 : r.X1;
                var along = x.Side < 2 ? g.Now.Y - g.Start.Y : g.Now.X - g.Start.X;
                x.At = Math.Clamp(Math.Round((g.Was[0] + along) / 0.05) * 0.05, lo + x.CutW / 2, Math.Max(lo + x.CutW / 2, hi - x.CutW / 2));
                BdChanged();
                return;
            }
        }
    }

    /// <summary>The drawn rectangle of a Room or Solid drag (snapped; a room's edges onto its neighbours' wall lines).</summary>
    private (double X0, double X1, double Z0, double Z1) BdDrawn(BdDragState g)
    {
        var room = _bdTool == BdTool.Room;
        double ax = Math.Min(g.Start.X, g.Now.X), bx = Math.Max(g.Start.X, g.Now.X), az = Math.Min(g.Start.Y, g.Now.Y), bz = Math.Max(g.Start.Y, g.Now.Y);
        if (room)
            return (BdSnapEdge(ax, true, 0, 1), BdSnapEdge(bx, true, 0, -1), BdSnapEdge(az, false, 0, 1), BdSnapEdge(bz, false, 0, -1));
        return (_bd.SnapTo(ax), _bd.SnapTo(bx), _bd.SnapTo(az), _bd.SnapTo(bz));
    }

    private void BdDrawDone(BdDragState g)
    {
        var (x0, x1, z0, z1) = BdDrawn(g);
        if (_bdTool == BdTool.Room)
        {
            if (x1 - x0 < BdRoom.MinSize || z1 - z0 < BdRoom.MinSize)
            {
                BdSay("Drag out a room at least a metre each way.");
                return;
            }
            if (_bd.Rooms.Count >= BuildingDesign.MaxRooms)
            {
                BdSay($"A building holds {BuildingDesign.MaxRooms} rooms at most.");
                return;
            }
            var r = new BdRoom { Id = _bd.NewId(), Storey = _bdStorey, X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Walls = _bd.Walls.Copy() };
            _bd.Rooms.Add(r);
            BdCommit();
            BdSelect("room", r.Id);
        }
        else
        {
            if (x1 - x0 < 0.2 || z1 - z0 < 0.2)
            {
                BdSay("Drag out a Solid at least 20 cm each way.");
                return;
            }
            if (_bd.Solids.Count >= BuildingDesign.MaxSolids)
            {
                BdSay($"A building holds {BuildingDesign.MaxSolids} Solids at most.");
                return;
            }
            var s = new BdSolid { Id = _bd.NewId(), Storey = _bdStorey, X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Height = _bd.Storeys[_bdStorey].Height, Down = _bdStorey == _bd.Ground ? _bd.Storeys[_bdStorey].Slab + _bd.FootDepth : 0 };
            _bd.Solids.Add(s);
            BdCommit();
            BdSelect("solid", s.Id);
        }
    }

    // ---------- what is drawn

    private static DesignGeo BdGround()
    {
        // A slate ground plate round the plot with a 2 m grid on it, a hair under the ground storey's floor.
        const float r = 120, y = -0.012f;
        var p = new List<float>();
        var c = new List<uint>();
        var col = BuildingMesh.Rgba(0x1b1c18);
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(-r, -r), (r, -r), (r, r), (-r, -r), (r, r), (-r, r)])
        {
            p.AddRange([x, y, z]);
            c.Add(col);
        }
        return new DesignGeo { P = [.. p], C = [.. c] }.Bound();
    }

    private static DesignGeo BdGrid()
    {
        // The 2 m module's lines on the ground plate, out to 40 m, a hair over the plate and under the floor.
        const float r = 40, y = -0.006f;
        var p = new List<float>();
        var c = new List<uint>();
        for (var v = -r; v <= r + 0.01f; v += 2)
        {
            var col = BuildingMesh.Rgba(Math.Abs(v % 10) < 0.01f ? 0x34352d : 0x272822);
            p.AddRange([v, y, -r, v, y, r, -r, y, v, r, y, v]);
            c.AddRange([col, col, col, col]);
        }
        return new DesignGeo { P = [.. p], C = [.. c], Lines = true }.Bound();
    }

    /// <summary>The storey's overlay: room floors tinted, the pick, the handles, the drag's rectangle, ladders' rungs. Made again when it changes.</summary>
    private void BdOverlay(Vector2? plan)
    {
        var g = _bdDrag;
        var drawn = g is { Kind: "draw" } ? BdDrawn(g) : default;
        var key = $"{_bdLast.GetHashCode()}|{_bdDirty}|{_bdSolids?.GetHashCode()}|{_bdStorey}|{_bdSel}|{_bdSelId}|{_bdSelSide}|{_bdTool}|{drawn}";
        if (key == _bdOverKey)
            return;
        _bdOverKey = key;
        BdFree(ref _bdGeoOver);
        BdFree(ref _bdGeoOverLines);
        BdFree(ref _bdGeoTint);
        var y = _bd.Floor(_bdStorey);
        var tints = new List<(double, double, double, double, double, double)>();
        var picked = new List<(double, double, double, double, double, double)>();
        var lines = new List<(float, float, float, float, float, float)>();
        void Outline(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            float a = (float)x0, b = (float)x1, c = (float)y0, d = (float)y1, e = (float)z0, f = (float)z1;
            foreach (var yy in (ReadOnlySpan<float>)[c, d])
            {
                lines.Add((a, yy, e, b, yy, e)); lines.Add((b, yy, e, b, yy, f)); lines.Add((b, yy, f, a, yy, f)); lines.Add((a, yy, f, a, yy, e));
            }
            lines.Add((a, c, e, a, d, e)); lines.Add((b, c, e, b, d, e)); lines.Add((b, c, f, b, d, f)); lines.Add((a, c, f, a, d, f));
        }
        if (BdCutaway || _bdSel != null)
            foreach (var r in _bd.RoomsOn(_bdStorey))
                if (BdCutaway || (_bdSel is "room" or "wall" && r.Id == _bdSelId))
                    tints.Add((r.X0, r.X1, y + 0.006, y + 0.02, r.Z0, r.Z1));
        switch (_bdSel)
        {
            case "room" when _bd.Room(_bdSelId) is { } r:
                Outline(r.X0, r.X1, _bd.Floor(r.Storey), _bd.Ceiling(r.Top), r.Z0, r.Z1);
                if (r.Storey <= _bdStorey && r.Top >= _bdStorey)
                    for (var side = 0; side < 4; side++)
                    {
                        var (hx, hz) = BdHandle(r, side);
                        var h = MathF.Max(0.15f, _bdDist * 0.006f);
                        picked.Add((hx - h, hx + h, y + 0.02, y + 0.02 + 2 * h, hz - h, hz + h));
                    }
                break;
            case "wall" when _bd.Room(_bdSelId) is { } r:
            {
                var t = r.Wall(_bdSelSide).Thick;
                var (ax, sg) = BuildingSolids.Out(_bdSelSide);
                var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
                double f0 = Math.Min(face, face + sg * t), f1 = Math.Max(face, face + sg * t);
                double y0 = _bd.Floor(r.Storey), y1 = _bd.Ceiling(r.Top);
                if (ax == 0)
                    Outline(f0, f1, y0, y1, r.Z0, r.Z1);
                else
                    Outline(r.X0, r.X1, y0, y1, f0, f1);
                break;
            }
            case "solid" when _bd.Solid(_bdSelId) is { } s:
                Outline(s.X0, s.X1, _bd.Floor(s.Storey) - s.Down, _bd.Floor(s.Storey) + s.Height, s.Z0, s.Z1);
                break;
            case "door" when _bd.Door(_bdSelId) is { } x && _bd.Room(x.Room) is { } r:
            {
                var t = r.Wall(x.Side).Thick;
                var (ax, sg) = BuildingSolids.Out(x.Side);
                var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
                double f0 = Math.Min(face, face + sg * t), f1 = Math.Max(face, face + sg * t);
                var y0 = _bd.Floor(x.Storey) + x.Sill;
                if (ax == 0)
                    Outline(f0, f1, y0, y0 + x.H, x.At - x.CutW / 2, x.At + x.CutW / 2);
                else
                    Outline(x.At - x.CutW / 2, x.At + x.CutW / 2, y0, y0 + x.H, f0, f1);
                break;
            }
            case "ring" when _bd.Ring(_bdSelId) is { } gg && _bd.Room(gg.Room) is { } gr:
            {
                var yr = _bd.Ceiling(gr.Top) + gr.RoofThick;
                var hr = gg.D / 2;
                Outline(gg.X - hr, gg.X + hr, yr, yr + 0.3, gg.Z - hr, gg.Z + hr);
                break;
            }
            case "riser" when _bd.Riser(_bdSelId) is { } k:
            {
                var (x0, x1, z0, z1) = k.Footprint(_bd);
                Outline(x0, x1, _bd.Floor(k.Storey), _bd.Floor(k.Storey + 1), z0, z1);
                break;
            }
        }
        if (g is { Kind: "draw" })
            Outline(drawn.X0, drawn.X1, y, y + _bd.Storeys[_bdStorey].Height, drawn.Z0, drawn.Z1);
        // Ladders: two stiles and rungs up through the hatch (not a block: a fitting).
        var rungs = new List<(double, double, double, double, double, double)>();
        foreach (var k in _bd.Risers)
        {
            if (k.Kind != "Ladder" || (BdCutaway && k.Storey > _bdStorey))
                continue;
            var (x0, x1, z0, z1) = k.Footprint(_bd);
            double yb = _bd.Floor(k.Storey), yt = _bd.Floor(k.Storey + 1) + 1.0;
            // (against the hatch's far edge from its foot, so it is climbed facing it)
            var (cx, cz) = k.Dir switch { 0 => (x1 - 0.06, (z0 + z1) / 2), 2 => (x0 + 0.06, (z0 + z1) / 2), 3 => ((x0 + x1) / 2, z0 + 0.06), _ => ((x0 + x1) / 2, z1 - 0.06) };
            var across = k.Dir is 0 or 2;
            foreach (var sgn in (ReadOnlySpan<double>)[-1, 1])
            {
                var o = sgn * 0.25;
                rungs.Add(across ? (cx - 0.03, cx + 0.03, yb, yt, cz + o - 0.03, cz + o + 0.03) : (cx + o - 0.03, cx + o + 0.03, yb, yt, cz - 0.03, cz + 0.03));
            }
            for (var ry = yb + 0.3; ry < yt; ry += 0.3)
                rungs.Add(across ? (cx - 0.02, cx + 0.02, ry, ry + 0.03, cz - 0.25, cz + 0.25) : (cx - 0.25, cx + 0.25, ry, ry + 0.03, cz - 0.02, cz + 0.02));
        }
        var over = new List<(double, double, double, double, double, double)>(picked);
        if (over.Count > 0 || rungs.Count > 0)
        {
            var geo = BuildingMesh.Boxes(picked, BuildingMesh.Rgba(0x4dd4f5));
            var rg = BuildingMesh.Boxes(rungs, BuildingMesh.Rgba(0x5a6066));
            _bdGeoOver = new DesignGeo { P = [.. geo.P, .. rg.P], C = [.. geo.C, .. rg.C] }.Bound();
        }
        if (tints.Count > 0)
            _bdGeoTint = BuildingMesh.Boxes(tints, BuildingMesh.Rgba(0xf2992e, 70));
        if (lines.Count > 0)
            _bdGeoOverLines = BuildingMesh.Lines(lines, BuildingMesh.Rgba(0x4dd4f5));
    }

    /// <summary>Each room's name on the storey being drawn on, at its middle.</summary>
    private void BdLabels(ImDrawListPtr dl)
    {
        if (!BdCutaway && _bdSel == null)
            return;
        var y = (float)_bd.Floor(_bdStorey) + 0.1f;
        foreach (var r in _bd.RoomsOn(_bdStorey))
        {
            if (!BdCutaway && r.Id != _bdSelId)
                continue;
            if (BdScreen(new Vector3((float)(r.X0 + r.X1) / 2, y, (float)(r.Z0 + r.Z1) / 2)) is not { } at)
                continue;
            var text = $"{DesignBuildings.Name(_bd, r)}  {r.W:0.##} x {r.L:0.##} m";
            var sz = ImGui.CalcTextSize(text);
            var p = at - sz / 2;
            if (p.X < _bdYardMin.X || p.Y < _bdYardMin.Y || p.X + sz.X > _bdYardMax.X || p.Y + sz.Y > _bdYardMax.Y)
                continue;
            var b0 = p - new float2(4 * _scale, 2 * _scale);
            var b1 = p + sz + new float2(4 * _scale, 2 * _scale);
            ImDrawListExtensions.AddRectFilled(dl, in b0, in b1, new ImColor8(14, 19, 23, 170), 3 * _scale, default);
            ImDrawListExtensions.AddText(dl, in p, new ImColor8(232, 239, 245, 255), text);
        }
    }

    /// <summary>The building's numbers along the yard's foot: footprint, floor, height, blocks, and the bill of materials.</summary>
    private void BdFoot(ImDrawListPtr dl, float2 min, float2 max)
    {
        if (_bdStats is not { } st)
            return;
        var bill = string.Join(", ", st.Bill.Take(4).Select(b => $"{b.Material} {b.M3:0.#} m3 ({b.Units:0} units)"));
        var text = $"Footprint {st.Footprint:0} m2   Rooms {st.FloorArea:0} m2   Height {st.Height:0.0} m   Blocks {st.Blocks}   {bill}";
        var p0 = new float2(min.X, max.Y - 28 * _scale);
        ImDrawListExtensions.AddRectFilled(dl, in p0, in max, new ImColor8(14, 19, 23, 220), 0, default);
        var tp = new float2(min.X + 12 * _scale, max.Y - 22 * _scale);
        ImDrawListExtensions.AddText(dl, in tp, new ImColor8(232, 239, 245, 255), text);
    }
}
