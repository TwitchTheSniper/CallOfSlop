using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

public static partial class SelfTest
{
    /// <summary>
    /// Outcrops: two builds of a field draw the same rocks, within the budget; they stand over deposits of their own colour,
    /// not under solid boxes, and a vein reads as one long streak. A map file can't place them (the "Foliage" section), rocks
    /// don't sway, and a table can't give a surface kind an outcrop.
    /// </summary>
    private static void GatherOutcrops(Map map, ResourceField f, ResourceField f2, Action<bool, string> want)
    {
        f2.DrawAround(Vector3.Zero);
        var rocks = f.Drawn.Where(d => d.Type == FoliageType.Outcrop).ToArray();
        want(rocks.Length > 0 && rocks.SequenceEqual(f2.Drawn.Where(d => d.Type == FoliageType.Outcrop)), $"two fields drew different outcrops ({rocks.Length} rocks)");
        want(rocks.Length <= ResourceField.MaxDrawnOutcrops, $"{rocks.Length} rocks drawn");
        int over = 0, matched = 0, solid = 0;
        var iron = new List<Vector2>();
        var kinds = new HashSet<string>();
        foreach (var r in rocks)
        {
            var p = new Vector2(r.Position.X, r.Position.Z);
            if (f.KindAt(p.X, p.Y, false) is not { } k)
                continue;
            over++;
            if (k.Body?.Family is OreFamily.Veins or OreFamily.Bowl or OreFamily.Pipe)
            {
                matched++; // (their rocks are their own: quartz lines, a stained patch, a dark ring: ResourceOutcrops.cs)
                continue;
            }
            kinds.Add(k.Name);
            if (MathF.Abs(r.Color.X / r.Color.Z - k.OutcropTint.X / k.OutcropTint.Z) < 0.01f)
            {
                matched++;
                if (k.Name == "iron vein")
                    iron.Add(p);
            }
        }
        foreach (var b in map.Solid)
            if (b.Max.Y - b.Min.Y >= 0.4f && b.Max.X - b.Min.X <= 80 && b.Max.Z - b.Min.Z <= 80)
                solid += rocks.Count(r => r.Position.X > b.Min.X && r.Position.X < b.Max.X && r.Position.Z > b.Min.Z && r.Position.Z < b.Max.Z);
        // The biggest group of iron rocks, each within 14 m of the next: long and thin?
        var group = new int[iron.Count];
        for (var i = 0; i < group.Length; i++)
            group[i] = i;
        int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
        for (var i = 0; i < iron.Count; i++)
            for (var j = 0; j < i; j++)
                if (Vector2.DistanceSquared(iron[i], iron[j]) < 14 * 14)
                    group[Find(i)] = Find(j);
        var largest = iron.Select((_, i) => i).GroupBy(Find).OrderByDescending(g => g.Count()).FirstOrDefault()?.Select(i => iron[i]).ToArray() ?? [];
        var (length, across) = StreakShape(largest);
        Line($"gathering: {rocks.Length} outcrop rocks of {kinds.Count} kinds, {over} over a deposit, {matched} of its colour; biggest iron streak {largest.Length} rocks, {length:0} by {across:0} m");
        want(kinds.Count >= 2, $"outcrops show only {kinds.Count} kinds on {map.Name}");
        want(over >= rocks.Length * 0.9f, $"only {over} of {rocks.Length} rocks stand over a deposit");
        want(matched >= over * 0.9f, $"only {matched} of {over} rocks have their deposit's colour");
        want(solid == 0, $"{solid} rocks stand in solid boxes");
        want(largest.Length >= 40 && length >= 60 && length >= across * 2.5f, $"a vein isn't one long streak: {largest.Length} rocks, {length:0} by {across:0} m");
        var mesh = FoliageMeshes.Mesh(FoliageType.Outcrop, 0);
        var sways = false;
        for (var i = mesh.FirstIndex; i < mesh.FirstIndex + mesh.IndexCount; i++)
            sways |= FoliageMeshes.Vertices[FoliageMeshes.Indices[i] * FoliageMeshes.FloatsPerVertex + 6] != 0;
        want(mesh.IndexCount > 0 && FoliageMeshes.Triangles(FoliageType.Outcrop, 1) > 0 && !sways, "the outcrop mesh is empty or sways");
        want(ResourceTable.Parse("{\"format\":\"" + ResourceTable.Format + "\",\"kinds\":[{\"name\":\"x\",\"material\":\"wood\",\"layer\":\"surface\",\"cell\":99,\"chance\":1,\"radius\":[9,9],\"aspect\":[1,1],\"units\":1,\"outcrop\":{\"tint\":[0,0,0],\"spacing\":5,\"size\":[1,1]}}]}").Problem.Length > 0, "a surface kind's outcrop was accepted");
    }

    /// <summary>The length and width of a set of points along and across its main direction.</summary>
    private static (float Length, float Across) StreakShape(Vector2[] points)
    {
        if (points.Length == 0)
            return (0, 0);
        var mid = points.Aggregate(Vector2.Zero, (a, b) => a + b) / points.Length;
        float xx = 0, xz = 0, zz = 0;
        foreach (var p in points)
        {
            var d = p - mid;
            (xx, xz, zz) = (xx + d.X * d.X, xz + d.X * d.Y, zz + d.Y * d.Y);
        }
        var angle = 0.5f * MathF.Atan2(2 * xz, xx - zz);
        var axis = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var side = new Vector2(-axis.Y, axis.X);
        return (points.Max(p => Vector2.Dot(p, axis)) - points.Min(p => Vector2.Dot(p, axis)), points.Max(p => Vector2.Dot(p, side)) - points.Min(p => Vector2.Dot(p, side)));
    }

    /// <summary>
    /// A drill's whole hole on open ground: no overhang, a player falls in and climbs out every way with no head in the
    /// ground; stacked on a crater, and a crater in the hole, no head goes in the ground either (a pit there may be too deep
    /// to climb: counted, as with stacked craters).
    /// </summary>
    private static void DigShaftEscape()
    {
        if (Maps.Find(ConstructYardMap) is not { } yard || yard.Terrain is not { } t)
            return;
        yard.RestoreProps();
        World.SetMap(yard);
        var boxes = yard.AsBuiltSolid();
        var spots = new[] { new Vector2(8, -6), new Vector2(14, 10), new Vector2(-20, 0), new Vector2(2, 18) };
        var frag = Throwables.Get(ThrowableKind.Frag).Radius;
        var r = Math.Clamp(frag * Game.CraterPerBlast, Game.CraterMin, Game.CraterMax);
        int runs = 0, trapped = 0, wedged = 0, stackRuns = 0, pits = 0, overhangs = 0, scoopsMost = 0;
        var first = "";
        foreach (var s in spots)
        {
            var scoops = Hole(s.X, s.Y);
            scoopsMost = Math.Max(scoopsMost, scoops);
            // (measured where the hole is dug, at its column's middle: a top slopes to its corners, GroundTops)
            t.Edits.ColumnOf(s.X, s.Y, out var hi, out var hj);
            float hx = t.OriginX + (hi + 0.5f) * t.Edits.Size, hz = t.OriginZ + (hj + 0.5f) * t.Edits.Size;
            var deep = t.BaseGroundTop(hx, hz) - t.Sample(hx, hz);
            if (deep < DrillShaft.Depth || deep > DrillShaft.Depth + 0.5f || scoops > DrillShaft.Scoops)
                Fail($"a drill's hole at ({s.X}, {s.Y}): {scoops} scoops, {deep:0.00} m deep");
            for (var z = s.Y - 2.5f; z <= s.Y + 2.5f; z += 0.25f)
            for (var x = s.X - 2.5f; x <= s.X + 2.5f; x += 0.25f)
                if (t.Edits.TryColumn(x, z, out var sp) && sp.Length > 2)
                    overhangs++;
            Climb(s, true, ref runs, ref trapped);
            // A frag in the hole, off the middle, and the drill goes on.
            var c = new Vector3(s.X + 0.8f, 0, s.Y);
            c.Y = t.Sample(c.X, c.Z) + 0.25f;
            t.Edits.Apply(new DigOp(DigKind.Crater, c, r).Quantised);
            Hole(s.X, s.Y);
            Climb(s, false, ref stackRuns, ref pits);
            // A hole in a crater, off the middle.
            var o = new Vector3(s.X + 8, 0, s.Y + 8);
            o.Y = t.Sample(o.X, o.Z) + 0.25f;
            t.Edits.Apply(new DigOp(DigKind.Crater, o, r).Quantised);
            Hole(o.X + 0.6f, o.Z);
            Climb(new Vector2(o.X + 0.6f, o.Z), false, ref stackRuns, ref pits);
        }
        DigLine($"{World.Mover.GetType().Name}: drill holes at {spots.Length} spots: at most {scoopsMost} scoops, {overhangs} overhang points, {runs} ways out, {trapped} trapped; stacked: {stackRuns} ways out, {pits} pits, {wedged} ticks with a head in the ground");
        if (overhangs > 0 || trapped > 0 || wedged > 0)
            Fail($"a drill's hole left {overhangs} overhang points, trapped a player {trapped} of {runs} ways or wedged a head ({wedged} ticks); first: {first}");
        yard.RestoreProps();

        int Hole(float x, float z)
        {
            var n = 0;
            while (n < DrillShaft.Scoops + 2 && DrillShaft.Next(t, x, z, out var op) && t.Edits.Apply(op) > 0)
                n++;
            return n;
        }

        void Climb(Vector2 from, bool note, ref int count, ref int notOut)
        {
            for (var a = 0; a < 8; a++)
            {
                var yaw = a * MathF.PI / 4;
                var centre = new Vector3(from.X, t.Sample(from.X, from.Y), from.Y);
                if (WalledOff(boxes, centre, yaw, DrillShaft.Radius + 1))
                    continue;
                count++;
                var m = new MoveState { Position = new Vector3(from.X + 0.1f, t.Sample(from.X + 0.1f, from.Y + 0.1f), from.Y + 0.1f), Grounded = true };
                var outside = false;
                for (var k = 0; k < 4 * World.TickRate && !outside; k++)
                {
                    World.Simulate(ref m, new InputCmd { Buttons = Buttons.Forward | Buttons.Sprint | (k % 20 < 2 ? Buttons.Jump : Buttons.None), Yaw = yaw, SpeedPct = 100 });
                    var ceiling = t.CeilingAbove(m.Position.X, m.Position.Z, m.Position.Y + 0.05f);
                    if (m.Position.Y + World.HeightOf(m.Stance) > ceiling + 0.05f)
                    {
                        wedged++;
                        if (first.Length == 0)
                            first = $"head in the ground at ({m.Position.X:0.00}, {m.Position.Y:0.00}, {m.Position.Z:0.00})";
                    }
                    outside = Vector2.Distance(new Vector2(m.Position.X, m.Position.Z), from) > DrillShaft.Radius + 0.8f;
                }
                if (outside)
                    continue;
                notOut++;
                if (note && first.Length == 0)
                    first = $"not out of the hole at ({from.X}, {from.Y}) heading {a * 45} deg: ended at ({m.Position.X:0.00}, {m.Position.Y:0.00}, {m.Position.Z:0.00})";
            }
        }
    }
}
