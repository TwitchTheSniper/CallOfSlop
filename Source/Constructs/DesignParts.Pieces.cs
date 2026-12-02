using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the pieces (DesignParts.cs has the map of the files): one element a piece's copy (<see cref="AddPieces"/>), and what the
/// working ones do (step 3, Karl 2026-11-26): the drives and RCS nozzles push, a seat is sat in, and the flight computer flies them. Their
/// kinds go in the tables here (<see cref="RegisterPieces"/>).
/// </summary>
public static partial class DesignParts
{
    /// <summary>Pieces: one element a copy (its mirrored twin, its pair on the other body), welded to the band it stands on; then the flight computer.</summary>
    private static IEnumerable<int> AddPieces(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        for (var pi = 0; pi < d.Pieces.Count; pi++)
        {
            var p = d.Pieces[pi];
            if (d.Hull(p.Hull) is not { } h || PieceKinds.Find(p.Kind) is null || DesignSwitchPieces.Is(p.Kind))
                continue; // (a light switch is its room's: DesignParts.Switches.cs)
            var one = DesignScene.PieceMesh(d, p, copies: false, shut: true); // (its doors shut, each leaf its own element: DesignParts.Doors.cs)
            if (one.Tris == 0)
                continue;
            var w0 = DesignSeats.PlaceOf(d, p) ?? DesignLightBars.PlaceOf(d, p) ?? DesignHangar.PlaceOf(d, p) ?? DesignScene.Where(h, p);
            var rampFloor = p.Kind == DesignRamp.Kind ? DesignScene.RampDepth(d, p, w0) ?? 0 : 0; // (one drawing for every copy: its mirrors are of it)
            var sets = new List<(DesignMesh M, int Copy, DesignScene.Place W)> { (one, p.Copy, w0) };
            var flips = new List<(float S, float O)> { (1, 0) }; // (each copy's x as the first's: S x + O)
            if (p.Mirror)
            {
                var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
                sets.Add((Mirror(one, cx), p.Copy, Mirror(w0, cx))); // (its twin across its own body's centreline)
                flips.Add((-1, (float)(2 * cx)));
            }
            if (p.Pair && h.Copies == 2)
                for (int k = 0, n = sets.Count; k < n; k++)
                {
                    sets.Add((Mirror(sets[k].M, 0), 1 - sets[k].Copy, Mirror(sets[k].W, 0))); // (the same on the other body of the pair, across the ship)
                    flips.Add((-flips[k].S, -flips[k].O));
                }
            var trunk = PieceWeapons.MountOf(p.Kind) is { } mk ? -DesignScene.TrunkDepth(d, p, w0, -mk.Base) : double.NaN; // (a mount's trunk, short of a room in the way: drawn so by PieceMesh)
            var armour = DesignArmour.Is(p) ? DesignArmour.Solids(d, p) : null;
            var plateCells = armour is not null ? DesignArmour.PlateCells(d, p) : null;
            for (var k = 0; k < sets.Count; k++)
            {
                var m = sets[k].M;
                var glass = PieceKinds.Find(p.Kind)?.Socket == "window"; // (a window socket: its glass shatters, pressurised rooms)
                var e = new Element { Id = sets.Count > 1 ? $"p{pi}.{k}" : $"p{pi}", Kind = "piece", Name = p.Kind, Mesh = new LookBuilder(), Glass = glass };
                for (var tr = 0; tr < m.Tris; tr++)
                    if (!InLeaf(m, tr))
                        e.Mesh.AddTri(m, tr, Vector3.One, new Vector3(float.NaN), m.IsGlow(tr), anim: m.AnimOf(tr), zup: d.Stacked); // (its moving runs: DesignAnim)
                e.Area = e.Mesh.Area;
                e.Kg = e.Area * (glass ? GlassKgPerM2 : PieceKgPerM2);
                HullOf(e, Unleaved(m));
                if (armour is not null)
                    ArmourHulls(e, armour, flips[k]); // (its sockets' hulls: one over them all would fill the space under the plate)
                var at = els.Count;
                els.Add(e);
                if (st.BandAt(p.Hull, sets[k].Copy, (e.BoxMin.Z + e.BoxMax.Z) * 0.5f) is var b and >= 0)
                    Weld(els, b, at);
                Works(new PieceAt(p, e, at, sets[k].W, els, trunk));
                if (DesignLightBars.IsBar(p.Kind))
                    BarLamps(d, p, w0, sets[k].W, e); // (its lamps along its strip, moved to this copy's place)
                if (p.Kind == "Landing leg")
                    Leg(new PieceAt(p, e, at, sets[k].W, els), m); // (its leg is landing gear, not a door F works)
                else if (p.Kind == DesignRamp.Kind)
                    RampLeaves(new PieceAt(p, e, at, sets[k].W, els), m, rampFloor); // (its ramp and extension on their joints, F lowers them)
                else if (p.Kind == DesignArmour.Console)
                    ConsoleButtons(new PieceAt(p, e, at, sets[k].W, els), m); // (its buttons, each its own: DesignParts.Armour.cs)
                else if (armour is not null)
                    ArmourLeaf(new PieceAt(p, e, at, sets[k].W, els), m, plateCells!, flips[k]); // (its plate on its rams: DesignParts.Armour.cs)
                else if (DesignMining.Is(p.Kind) || DesignRealParts.Is(p.Kind))
                {
                    // (a skin real part's leaf is the part's drawing: the part itself is its own element, DesignParts.Real.cs)
                    // (its leaf is the bucket's drawing: the pressed bucket itself is fitted on the pad once the body is built, DesignParts.Buckets.cs)
                }
                else
                    PieceDoors(new PieceAt(p, e, at, sets[k].W, els), m); // (its door leaves, each a door of its own)
                if (p.Kind == "Boarding hatch" && k == 0)
                    HatchDrop(new PieceAt(p, e, at, sets[k].W, els), d); // (its ladder's foot, let down to the ground: the risers' stage links it to the ladder)
            }
            yield return els.Count;
        }
        Flight(els);
    }

    /// <summary>A ship air part (ShipAir.cs) from its part file: what it holds and does, nothing else (no power: a design carries no plant yet).</summary>
    private static ConstructPartDef AirStart(string part)
    {
        var d = ConstructParts.Need(part).ShallowCopy();
        d.Panels = [];
        d.PowerDraw = 0;
        return d;
    }

    /// <summary>A stand-off armour plate's rams' sockets (DesignArmour.Solids): one convex hull each, in this copy's place (the plate is its own element: ArmourLeaf).</summary>
    private static void ArmourHulls(Element e, List<List<double[]>> solids, (float S, float O) flip) => e.Hulls = [.. FlipHulls(e, solids, flip)];

    private static List<ConvexHull> FlipHulls(Element e, List<List<double[]>> solids, (float S, float O) flip)
    {
        var hulls = new List<ConvexHull>();
        var pts = new List<Vector3>();
        foreach (var set in solids)
        {
            pts.Clear();
            foreach (var q in set)
                pts.Add(new Vector3(flip.S * (float)q[0] + flip.O, (float)q[1], (float)q[2]));
            if (Extreme(pts) is { } hull)
                hulls.Add(hull);
            else
                Console.WriteLine($"[design] armour plate {e.Id}: a cell of {pts.Count} points came out flat and is left out of its collider");
        }
        return hulls;
    }

    /// <summary>This file's kinds: the drives, the RCS quads and the seat (by piece kind), and the thrust, seat and flight functions.</summary>
    private static void RegisterPieces(KindTable k)
    {
        k.Piece("Main drive", Drive);
        k.Piece("Small drive", Drive);
        k.Piece("Lift drive", Drive);
        k.Piece("Retro drive", Retro);
        k.Piece("RCS quad", Rcs);
        k.Piece("Heavy RCS", Rcs);
        k.Piece(DesignSeats.Kind, Seat);
        k.Piece("Life support unit", (in PieceAt a) => a.E.Fn = "air"); // (pressurised rooms: the designer's unit is the game's Life Support Unit, and its tanks Oxygen Tanks)
        k.Piece("Oxygen tanks", (in PieceAt a) => a.E.Fn = "airtank");
        foreach (var f in DesignFurnishings.All)
            if (DesignFurnishings.Oxygen(f.Name) > 0)
                k.Piece(f.Name, (in PieceAt a) => (a.E.Fn, a.E.Oxygen) = ("garden", (float)(DesignFurnishings.Oxygen(a.P.Kind) * a.P.Size * a.P.Size))); // (its plants make oxygen: ShipAir.cs)
        k.Fn("garden", e =>
        {
            var d = AirStart("Life Support Unit");
            (d.Air, d.AirHolds, d.AirMakes) = (AirPart.Garden, 0, e.Oxygen * ShipAir.PerPersonMinute);
            return d;
        });
        k.Fn("air", _ =>
        {
            var d = AirStart("Life Support Unit");
            d.ServiceAs = "Life Support Unit"; // (a serviced machine: its Tune, the network's shells' rounds, its spares by tube; ServiceTable.MachineOf)
            d.PowerDraw = UnitWatts; // (on a ship with a reactor or batteries it runs on their charge, and stops with them: DesignParts.Power.cs)
            return d;
        });
        k.Fn("airtank", _ => AirStart("Oxygen Tank"));
        k.Piece("Suit locker", (in PieceAt a) => a.E.Fn = "suits"); // (a locker of space suits: F puts one on, filled from the ship's air)
        k.Fn("suits", _ => AirStart("Space Suit Locker"));
        k.Fn("thrust", ThrustStart, ThrustFinish);
        k.Fn("seat", _ => SeatTemplate.ShallowCopy(), SeatFinish);
        k.Fn("flight", FlightStart);
        k.Fn("gear", GearStart);
    }

    // ---- Landing legs and the boarding ladder's drop ---------------------------------------------------------------------------

    // The Landing leg's drawing (PieceKinds "Landing leg", its frame's +Y out of the skin): the pod 0 to 0.9, the strut to 3.0, the pad to 3.25, 0.85 across.
    private const float PodDepth = 0.9f, PadTop = 3.0f, PadSole = 3.25f, PadRadius = 0.85f;
    public const float LegSeconds = 3.5f; // a leg's way up or down (a leg pod's: LegPodParts)
    // Its foot's spring (the XL leg pod's, whose keel stands about as high: LegPodParts), the travel by the piece's size.
    private const float FootTravel = 0.1375f, FootHz = 2.283f, FootDamping = 0.6f;
    // The boarding hatch's ladder as the piece draws it: up to 2.2 m of well, to the floor over it (PieceKinds.BoardingHatch); its drop's rails just outside the well's
    // ladder's (x 0.25-0.3) and its rungs a half step off theirs, so nothing lies on a face of the fixed ladder; its foot this high over the ground;
    // each section's run (s).
    private const float DropFootClear = 0.35f, DropSeconds = 1.5f;
    private const int MaxDropSections = 6; // (past the piece's 1 to 3 when its well is too shallow for them to reach the ground)

    /// <summary>
    /// A Landing leg's leg (its leaf 0: strut and pad) as landing gear (ConstructDoors "Landing gear"): a held door that slides along the
    /// piece's +Y, worked by the helm's gear key (<see cref="CDoorDef.Gear"/> 2) with every other leg. It is made as drawn, down, and starts
    /// settled open (its DoorOpen setting's default, <see cref="GearStart"/>), so a design stands on its legs as the designer shows it; up, it
    /// draws in until its pad meets the pod. Its one solid box is its pad (its foot box: what stands on the ground, sprung as a leg pod's foot,
    /// ConstructPhysics.GearFeet, and what GearLift lifts the craft by as the legs come down on the ground); the strut is drawn only. Welded to its pod.
    /// </summary>
    private static void Leg(in PieceAt a, DesignMesh m)
    {
        if (m.Leaves?.Find(l => l.Leaf == 0) is not { } l || l.To <= l.From)
            return;
        var (s, o, x, y, z) = (a.S, a.O, a.X, a.Y, a.Z);
        var e = new Element { Id = $"{a.E.Id}.leg", Kind = "gear", Name = "Landing leg", Fn = "gear", Mesh = new LookBuilder() };
        for (var t = l.From; t < l.To; t++)
            e.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN));
        // The pad's box, in the ship's frame (its part stands square to the ship: a keel's slant is a few degrees).
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var q = o + s * (x * ((i & 1) != 0 ? PadRadius : -PadRadius) + y * ((i & 2) != 0 ? PadSole : PadTop) + z * ((i & 4) != 0 ? PadRadius : -PadRadius));
            (lo, hi) = (Vector3.Min(lo, q), Vector3.Max(hi, q));
        }
        e.Boxes = [new ElementBox(lo, hi)];
        (e.BoxMin, e.BoxMax) = (lo, hi);
        e.Area = e.Mesh.Area;
        e.Kg = MathF.Max(20f, e.Area * PieceKgPerM2);
        a.E.Kg = MathF.Max(1f, a.E.Kg - e.Kg);
        var dir = NearestDir(y);
        var travel = Math.Clamp((PadSole - PodDepth) * s, 0.05f, 20f); // (up, its sole at the pod's underside)
        e.Door = new CDoorDef
        {
            Slide = true, Held = true, Axis = dir, Travel = travel, Shift = ConstructParts.DirVector(dir) * travel, Seconds = LegSeconds, Hang = 0, Gear = 2,
            SpringTravel = Math.Clamp(FootTravel * s, 0.02f, 0.9f), SpringHz = Math.Clamp(FootHz / MathF.Sqrt(MathF.Max(0.1f, s)), 0.3f, 10f), SpringDamp = FootDamping,
        };
        a.Els.Add(e);
        Weld(a.Els, a.At, a.Els.Count - 1);
    }

    /// <summary>A landing leg's part: the door template's, settled open from the start (its legs down, as drawn).</summary>
    private static ConstructPartDef GearStart(Element e)
    {
        var d = DoorTemplate.ShallowCopy();
        d.Config = [.. d.Config.Select(c => c.Id == CfgKey.DoorOpen ? c.Copy(dflt: 1f) : c)];
        return d;
    }

    /// <summary>
    /// Where a design's lowest landing pad's sole is (the ship's Y, its legs down: what it stands on), or null with no legs; from the pieces as
    /// drawn (a mirrored leg's is as high).
    /// </summary>
    private static float? StandY(ShipDesign d)
    {
        float? low = null;
        foreach (var p in d.Pieces)
            if (p.Kind == "Landing leg" && d.Hull(p.Hull) is { } h)
            {
                var w = DesignScene.Where(h, p);
                var y = (float)(w.O[1] - w.Y[1] * p.Recess + w.Y[1] * PadSole * p.Size);
                low = low is { } v ? MathF.Min(v, y) : y;
            }
        return low;
    }

    /// <summary>
    /// A boarding hatch's drop (step 4: from the ground nobody could reach the belly ladder's foot, 3.2 m up on the Zero Day's legs): a short
    /// ladder of 1 to 3 telescoping sections (the piece's <see cref="Piece.Segments"/>, Karl 2026-11-27), each two rails and rungs stowed up
    /// the hatch's well beside the drawn ladder's rails, each nested in front of the one before, and each a slide door: section k runs out
    /// k + 1 shares of the reach in the same time, so they telescope out together until the last's foot is <see cref="DropFootClear"/> over
    /// the ground the design stands on with its legs down. Each section is as long as the well holds, and keeps <see cref="DropOverlap"/> of
    /// itself in the one above. The sections and the hatch's lid are one staged group (<see cref="CDoorDef.Seq"/>): the lid opens first and the
    /// ladder comes down once it rests open; shutting, the ladder comes up first and then the lid shuts. The risers' stage welds them to the
    /// hatch's ladder and lowers that ladder's foot by the reach (<see cref="DropOnto"/>): F on the ladder (or on the drop, once it is down)
    /// climbs it, a climb waits for it (StowedFoot), and the climb starts from the ground. None when the design has no legs or its belly is a step up.
    /// </summary>
    private static void HatchDrop(in PieceAt a, ShipDesign d)
    {
        if (StandY(d) is not { } ground || a.Y.Y > -0.9f)
            return; // (no legs; or the hatch isn't on a belly: it has no ladder, DesignParts.Risers.cs)
        var p = a.P;
        var s = a.S;
        var n = DesignRamp.LadderSegmentsOf(p);
        var gap = a.O.Y - ground - DropFootClear; // (from its foot on the skin, where the drawn ladder's rails end)
        var well = (float)DesignScene.HatchWellDepth(d, p, a.W) * s; // (in to the floor over it: a shallow one stows more, shorter sections)
        var chosen = n;
        while (n < MaxDropSections && gap / n > well - (n > 1 ? DropOverlap * s : 0))
            n++;
        if (n != chosen)
            Console.WriteLine($"[design] \"{d.Name}\": the {p.Kind} {a.E.Id}'s well is {well:0.00} m deep: its ladder comes down in {n} sections, not the {chosen} set, to reach the ground");
        var over = n > 1 ? DropOverlap * s : 0;
        var step = MathF.Min(gap / n, well - over); // (each section's run out of the one above)
        if (step * n < gap - 0.05f)
            Console.WriteLine($"[design] \"{d.Name}\": the {p.Kind} {a.E.Id}'s ladder stows in a {well:0.00} m well and comes down {step * n:0.0} of {gap:0.0} m: its foot is {gap - step * n + DropFootClear:0.0} m over the ground");
        if (step * n < 0.3f)
            return;
        var len = (step + over) / s; // (each section's length, the hatch's frame: stowed, from len into the ship to the skin)
        var across = PieceKinds.Find(p.Kind)?.Footprint is not null ? (float)p.Hole : 1f;
        var w = a.W;
        var (o, ax, ay, az) = (a.O, a.X, a.Y, a.Z);
        Vector3 P(float x, float y, float z) => o + s * (ax * (x * across) + ay * y + az * (z * across));
        var seq = (ushort)(a.At + 1); // (the hatch's own group: its piece element's index is unique on the body)
        for (var k = 0; k < n; k++)
        {
            // Section k in front of the one before (towards the well's middle, away from the drawn ladder at the well's wall), on rails just
            // outside the drawn ladder's, its rungs a half step off theirs: nothing lies on another's face.
            var z0 = 0.385f - DropNest * k;
            var m = new DesignMesh();
            m.Frame(w.O[0] - w.Y[0] * p.Recess, w.O[1] - w.Y[1] * p.Recess, w.O[2] - w.Y[2] * p.Recess, w.X, w.Y, w.Z, p.Size, across);
            m.Box(-0.35, -len, z0, -0.305, 0, z0 + 0.04, PieceKinds.Amber);
            m.Box(0.305, -len, z0, 0.35, 0, z0 + 0.04, PieceKinds.Amber);
            for (var r = -len + 0.15; r < -0.05; r += 0.3)
                m.Box(-0.305, r, z0 + 0.01, 0.305, r + 0.04, z0 + 0.03, PieceKinds.Gun);
            var e = new Element { Id = k == 0 ? $"{a.E.Id}.drop" : $"{a.E.Id}.drop{k + 1}", Kind = "ladder", Name = "Boarding ladder", Fn = "door", Mesh = new LookBuilder() };
            for (var t = 0; t < m.Tris; t++)
                e.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN));
            // One box over its rails and rungs (the look's ray finds it anywhere on it; a ladder meets nobody: SkinOnly).
            var (b0, b1) = (P(-0.35f, -len, z0), P(0.35f, 0, z0 + 0.04f));
            e.Boxes = [new ElementBox(Vector3.Min(b0, b1), Vector3.Max(b0, b1))];
            (e.BoxMin, e.BoxMax) = (e.Boxes[0].Min, e.Boxes[0].Max);
            e.Area = e.Mesh.Area;
            e.Kg = MathF.Max(5f, (step + over) * DropKgPerM);
            e.Door = new CDoorDef { Slide = true, Axis = NearestDir(a.Y), Travel = Math.Clamp(step * (k + 1), 0.05f, 20f), Seconds = DropSeconds, Hang = 0, Seq = seq, SeqStage = ConstructDoors.SeqFollows };
            a.Els.Add(e);
            Weld(a.Els, a.At, a.Els.Count - 1);
        }
        if (LidOf(a.Els, a.E.Id) is var lid and >= 0 && a.Els[lid].Door is { } ld)
            (ld.Seq, ld.SeqStage) = (seq, ConstructDoors.SeqLeads); // (the lid leads: open before the ladder comes down, shut after it is up)
        else
            Console.WriteLine($"[design] the {p.Kind} {a.E.Id} has no lid: its ladder comes down on its own");
    }

    private const float DropKgPerM = 12f; // (two light rails and their rungs, a section)
    private const float DropOverlap = 0.3f, DropNest = 0.05f; // (each section kept in the one above; each nested this far in front of it)

    /// <summary>
    /// The risers' stage, a boarding hatch's ladder just made (element <paramref name="ladder"/>, hatch piece <paramref name="piece"/>): welded to
    /// each section of the hatch's drop if it has one, and its foot let down by the drop's reach (its last section's travel), so the climb runs
    /// from the drop's foot to the ladder's top.
    /// </summary>
    private static void DropOnto(List<Element> els, int ladder, int piece)
    {
        var reach = 0f;
        for (var k = 0; k < els.Count; k++)
            if (els[k].Door is { } dd && IsDropOf(els[k].Id, piece))
            {
                reach = MathF.Max(reach, dd.Travel);
                Weld(els, k, ladder);
            }
        els[ladder].LadderFoot -= reach;
    }

    /// <summary>Whether element id <paramref name="id"/> is a section of hatch piece <paramref name="piece"/>'s drop ("p3.drop", "p3.0.drop2" ...).</summary>
    private static bool IsDropOf(string id, int piece)
    {
        foreach (var head in (ReadOnlySpan<string>)[$"p{piece}.drop", $"p{piece}.0.drop"])
            if (id.StartsWith(head, StringComparison.Ordinal) && (id.Length == head.Length || char.IsDigit(id[head.Length])))
                return true;
        return false;
    }

    /// <summary>A drive pushes along its bell's axis, away from its exhaust.</summary>
    private static void Drive(in PieceAt a)
    {
        var (p, e, s) = (a.P, a.E, a.S);
        var (bell, force, mouth) = DesignStats.DriveOf(p.Kind) ?? DesignStats.DriveOf("Small drive")!.Value; // (the designer's stats push the same: DesignStats.cs)
        e.Fn = "thrust";
        e.Exhaust = Vector3.Normalize(a.Y);
        e.ThrustAt = a.O + a.Y * (bell * s);
        e.Force = force * s * s;
        e.Mouth = mouth * s; // (the bell's mouth in PieceKinds' drawing)
    }

    /// <summary>A retro drive pushes astern from its pod's bell, which faces ahead along its frame's Z (PieceKinds' drawing).</summary>
    private static void Retro(in PieceAt a)
    {
        var (e, s) = (a.E, a.S);
        e.Fn = "thrust";
        e.Exhaust = Vector3.Normalize(a.Z);
        e.ThrustAt = a.O + a.Y * (0.45f * s) + a.Z * (RetroDriveBell * s);
        e.Force = RetroDriveN * s * s;
        e.Mouth = 0.96f * s;
    }

    /// <summary>An RCS quad gets an element for each of its four nozzles, welded to it.</summary>
    private static void Rcs(in PieceAt a)
    {
        var (p, e, s, els, o, x, y, z) = (a.P, a.E, a.S, a.Els, a.O, a.X, a.Y, a.Z);
        var k = DesignStats.RcsScale(p.Kind, p.Size);
        // The four nozzles as the drawing has them (DesignFittings.Rcs): along its X at 0.55, along its Z at 0.6, 0.3 out.
        var outs = DesignStats.RcsNozzleOut;
        Span<(Vector3 Dir, float Out)> nozzles = [(x, outs[0]), (-x, outs[1]), (z, outs[2]), (-z, outs[3])];
        for (var n = 0; n < nozzles.Length; n++)
        {
            var dir = Vector3.Normalize(nozzles[n].Dir);
            var mid = o + y * (0.3f * k) + dir * (0.2f * k); // (its box inside the quad's block, under its hull)
            var ne = new Element
            {
                Id = $"{e.Id}.n{n}", Kind = "nozzle", Name = $"{p.Kind} nozzle", Fn = "thrust", Exhaust = dir, ThrustAt = o + y * (0.3f * k) + dir * (nozzles[n].Out * k),
                Force = RcsNozzleN * k * k, Mouth = (n < 2 ? 0.08f : 0.1f) * k, Kg = e.Kg * NozzleShare, BoxMin = mid - new Vector3(0.06f * k), BoxMax = mid + new Vector3(0.06f * k),
            };
            e.Kg -= ne.Kg;
            els.Add(ne);
            Weld(els, a.At, els.Count - 1);
        }
    }

    /// <summary>A seat is sat in, facing the way its place faces.</summary>
    private static void Seat(in PieceAt a)
    {
        var (p, e, s) = (a.P, a.E, a.S);
        e.Fn = "seat";
        e.Role = p.Role;
        e.Kg = SeatKg * s;
        e.SeatAt = a.O + a.Z * (0.3f * s) + a.Y * 0.004f; // (the sitter's feet, at the seat pan's front edge)
        e.Rot = Facing(-a.Z, a.Y); // (a seat's sitter faces its part's -z: Construct.SeatForward)
        e.SeatTurn = TurnPast(e.Rot, a.Z); // (and the rest of the designer's free turn, about its up: ConstructPartDef.SeatTurn)
    }

    /// <summary>
    /// The yaw (radians, about the part's +y) that turns a part already turned by <paramref name="rot"/> so its -z points along
    /// <paramref name="ahead"/> (the ship's frame), as near as a turn about its up can: within 45 degrees, since Rot24 is the nearest.
    /// </summary>
    private static float TurnPast(byte rot, Vector3 ahead)
    {
        var v = Vector3.Transform(Vector3.Normalize(ahead), Quaternion.Conjugate(Rot24.Quat(rot))); // (where its sitter should look, in the part's frame)
        return v.X * v.X + v.Z * v.Z < 1e-8f ? 0 : MathF.Atan2(-v.X, -v.Z); // (a turn of t about +y takes -z to (-sin t, 0, -cos t))
    }

    /// <summary>
    /// The flight computer: a design with thrust and a seat gets one Flight Stabilizer of its own (a hidden element inside its helm, else its
    /// first seat), so the helm flies it with nothing wired: it finds the drives and the nozzles as it finds any thrusters.
    /// </summary>
    private static void Flight(List<Element> els)
    {
        if (!els.Any(x => x.Fn == "thrust" || x.RealThrust)) // (a design's drives, or an engine's bell: DesignParts.Engines.cs)
            return;
        if (els.Any(x => x.Real.Length > 0 && ConstructParts.Find(x.Real) is { Role: PartRole.FuelTank })) // (fuel tanks aboard, the real Ship Fuel Tanks: its drives burn from them; DesignParts.Power.cs)
            foreach (var x in els)
                x.Burns |= x.Fn == "thrust";
        var seat = els.FindIndex(x => x.Fn == "seat" && x.Role == "Helm");
        if (seat < 0)
            seat = els.FindIndex(x => x.Fn == "seat");
        if (seat < 0)
            return;
        var at = ((els[seat].BoxMin + els[seat].BoxMax) * 0.5f) with { Y = els[seat].BoxMin.Y + 0.2f };
        els.Add(new Element { Id = "flight", Kind = "flight", Name = "flight computer", Fn = "flight", Kg = FlightKg, BoxMin = at - new Vector3(0.08f), BoxMax = at + new Vector3(0.08f) });
        Weld(els, seat, els.Count - 1);
    }

    private static ConstructPartDef ThrustStart(Element e)
    {
        var d = ThrustTemplate.ShallowCopy();
        // A design with fuel tanks burns from them, all plumbed (DesignParts.Power.cs); one with none flies unfed (ConstructPhysics.ThrusterLive).
        d.ThrustFuel = e.Burns ? EngineFuel.Fuel : EngineFuel.None;
        d.ThrustBurn = e.Burns ? MathF.Max(0.01f, e.Force / 1e6f * BurnPerMn) : 0;
        d.ShipPlumbed = e.Burns;
        d.ThrustPower = 0;
        return d;
    }

    private static void ThrustFinish(Element e, ConstructPartDef def)
    {
        // Pushes away from its exhaust, exactly (Construct.BuildThrusters reads ThrustExhaust); its flame along the nearest axis.
        def.ThrustExhaust = Vector3.Normalize(e.Exhaust);
        def.ThrustDir = NearestDir(def.ThrustExhaust);
        def.ThrustAt = e.ThrustAt;
        def.ThrustForce = e.Force;
        def.ThrustSpool = e.Kind == "nozzle" ? 0.15f : 0.5f;
        def.ThrustRcs = e.Kind == "nozzle";
        // Its flame from its mouth, not its force (a part file's sqrt(F) rule made a 5 MN nozzle's jet 4.5 m wide and 29 m long
        // from a 12 cm nozzle): a drive's a long plume, a nozzle's a short puff.
        var r = 0.9f * e.Mouth;
        def.Flames = [new FlameDef { At = e.ThrustAt, Dir = def.ThrustDir, Radius = r, Length = r * (e.Kind == "nozzle" ? 5f : 4f), Kind = FxKind.Rocket, Source = FlameSource.Thrust }];
    }

    private static void SeatFinish(Element e, ConstructPartDef def)
    {
        def.SeatAt = e.SeatAt;
        def.SeatTurn = e.SeatTurn == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, e.SeatTurn);
        var (station, helm) = DesignSeats.StationOf(e.Role);
        def.Helm = helm;
        def.DefaultSetting = (byte)station; // (its Station setting: CockpitStations)
    }

    private static ConstructPartDef FlightStart(Element e)
    {
        // The Flight Stabilizer itself, on Ship keys (its keys setting's default; the rest of its settings as the part's).
        var d = ConstructParts.Need("Flight Stabilizer").ShallowCopy();
        d.Config = [.. d.Config.Select(c => c.Id == CfgKey.Keys ? c.Copy(dflt: (float)FlightPattern.Ship) : c)];
        d.Gyro = 0; // (it turns the ship by its RCS)
        d.Panels = [];
        return d;
    }

    /// <summary>The nearest of the six directions to <paramref name="v"/> (ConstructParts.DirVector's index).</summary>
    private static byte NearestDir(Vector3 v)
    {
        byte best = 0;
        var most = float.MinValue;
        for (byte k = 0; k < 6; k++)
            if (Vector3.Dot(ConstructParts.DirVector(k), v) is var dot && dot > most)
                (most, best) = (dot, k);
        return best;
    }
}
