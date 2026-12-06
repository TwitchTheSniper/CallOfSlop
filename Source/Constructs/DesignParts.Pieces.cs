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
            var one = DesignScene.PieceMesh(d, p, copies: false, shut: true, blanks: false, square: true); // (its doors shut, each leaf its own element: DesignParts.Doors.cs; an empty module socket's cover drawn while empty, ConstructRender.DrawSocketBlanks)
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
            var armour = DesignArmour.Is(p) ? DesignArmour.Solids(d, p) : null;
            var plateCells = armour is not null ? DesignArmour.PlateCells(d, p) : null;
            for (var k = 0; k < sets.Count; k++)
            {
                var m = sets[k].M;
                var glass = PieceKinds.Find(p.Kind)?.Socket == "window"; // (a window socket: its glass shatters, pressurised rooms)
                var e = new Element { Id = sets.Count > 1 ? $"p{pi}.{k}" : $"p{pi}", Kind = "piece", Name = p.Kind, Mesh = new LookBuilder(), Glass = glass };
                // A window's glass and its frame are two elements: the glass collides as slabs on its panes and shatters alone
                // (DesignParts.Windows.cs, Sean 2026-12-06: windows had no collider, their own opening clipped it away).
                var frame = glass && m.Panes is { Count: > 0 } ? SplitWindow(e, m, d.Stacked) : null;
                if (!glass || m.Panes is not { Count: > 0 })
                {
                    for (var tr = 0; tr < m.Tris; tr++)
                        if (!InLeaf(m, tr))
                            e.Mesh.AddTri(m, tr, Vector3.One, new Vector3(float.NaN), m.IsGlow(tr), anim: m.AnimOf(tr), zup: d.Stacked); // (its moving runs: DesignAnim)
                    e.Area = e.Mesh.Area;
                    e.Kg = e.Area * (glass ? GlassKgPerM2 : PieceKgPerM2);
                    HullOf(e, Unleaved(m));
                }
                if (armour is not null)
                    ArmourHulls(e, armour, flips[k]); // (its sockets' hulls: one over them all would fill the space under the plate)
                var at = els.Count;
                els.Add(e);
                var b = st.BandAt(p.Hull, sets[k].Copy, (e.BoxMin.Z + e.BoxMax.Z) * 0.5f);
                if (b >= 0)
                    Weld(els, b, at);
                if (frame != null)
                {
                    els.Add(frame);
                    Weld(els, b >= 0 ? b : at, els.Count - 1); // (on the band beside its glass: the glass going leaves it standing)
                }
                Works(new PieceAt(p, e, at, sets[k].W, els));
                for (var i = at + 1; i < els.Count; i++)
                    if (els[i].Fn == SockStoreFn)
                        StoreUnder(h, els[i], sets[k].W); // (a socket's rounds' store, laid beside it: kept in under a curved skin)
                if (DesignSocketPads.Of(h, p, sets[k].W) is { } tilt) // (a socket plate turned onto the skin, lifted, its skirt: DesignSocketPads)
                    TiltPlate(p, h, els, at, b, tilt, d.Stacked);
                ShroudElement(d, h, p, sets[k].W, els, at, b); // (an engine's shroud, on the band, not the engine: DesignParts.Shrouds.cs)
                if (DesignLightBars.IsBar(p.Kind))
                    BarLamps(d, p, w0, sets[k].W, e); // (its lamps along its strip, moved to this copy's place)
                if (p.Kind == DesignVehicles.Skip)
                    SkipLeaves(new PieceAt(p, e, at, sets[k].W, els), m); // (its Tipper Body on a hinge, its tip lever: DesignParts.Skips.cs)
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

    /// <summary>
    /// A socket plate turned onto the skin (Sean, 2026-12-04: DesignSocketPads): the elements its piece's work laid out square about its foot
    /// (from <paramref name="first"/> on: an engine's socket, plug, bell and train, a module socket and its rounds' store) ride one freeform
    /// segment welded to its band (<paramref name="anchor"/>), turned and lifted as the designer draws them; and its skirt, in the skin's
    /// colour, is an element of its own on the band. Past the body's joints or freeform welds it stands square, logged.
    /// </summary>
    private static void TiltPlate(Piece p, HullBody h, List<Element> els, int first, int anchor, DesignSocketPads.Tilt t, bool zup)
    {
        var skirt = new DesignMesh();
        DesignSocketPads.Skirt(h, t.Pad, skirt, h.Paint(t.Foot[2] - h.Z, 0.5, 1, 0, plain: true), !DesignEngines.Socketed(p.Kind));
        if (skirt.Tris > 0)
        {
            var s = new Element { Id = els[first].Id + ".pad", Kind = "piece", Name = p.Kind + " pad", Mesh = new LookBuilder(), NoCollider = true };
            for (var tr = 0; tr < skirt.Tris; tr++)
                s.Mesh.AddTri(skirt, tr, Vector3.One, new Vector3(float.NaN), false, zup: zup);
            (s.BoxMin, s.BoxMax) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            for (var i = 0; i + 2 < skirt.P.Count; i += 3)
            {
                var v = new Vector3((float)skirt.P[i], (float)skirt.P[i + 1], (float)skirt.P[i + 2]);
                (s.BoxMin, s.BoxMax) = (Vector3.Min(s.BoxMin, v), Vector3.Max(s.BoxMax, v));
            }
            s.Area = s.Mesh.Area;
            s.Kg = MathF.Max(0.5f, s.Area * SkinKgPerM2); // (a strip of skin)
            els.Add(s);
            Weld(els, anchor >= 0 ? anchor : first, els.Count - 1);
        }
        if (!t.Moves)
            return;
        var last = skirt.Tris > 0 ? els.Count - 1 : els.Count; // (the skirt stays on the band)
        if (anchor < 0)
        {
            Console.WriteLine($"[design] the {p.Kind} {els[first].Id} stands square: no hull band under it to weld its turned plate to");
            return;
        }
        var joints = 0;
        var free = 0;
        foreach (var x in els)
            if (x.Joint != null)
            {
                joints++;
                if (x.Joint.Type == JointType.Fixed)
                    free++;
            }
        if (joints + 1 > Construct.MaxJoints || free + 1 > Freeform.MaxPerConstruct)
        {
            Console.WriteLine($"[design] the {p.Kind} {els[first].Id} stands square: the body's {(free + 1 > Freeform.MaxPerConstruct ? $"{Freeform.MaxPerConstruct} freeform welds" : $"{Construct.MaxJoints} joints")} are all used");
            return;
        }
        // (R's columns are where the square frame's axes go; a Matrix4x4's rows are, as Facing builds one)
        var r = t.R;
        var m = new Matrix4x4((float)r[0], (float)r[3], (float)r[6], 0, (float)r[1], (float)r[4], (float)r[7], 0, (float)r[2], (float)r[5], (float)r[8], 0, 0, 0, 0, 1);
        var frame = new FreeFrame(V(t.Foot), V(t.O), Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m)));
        var seg = (byte)(joints + 1);
        for (var i = first; i < last; i++)
            if (els[i].Fn != SockStoreFn) // (a socket's rounds' store stays in the hull: it may move to a Shell magazine, SocketMagazines)
                (els[i].Free, els[i].Seg) = (frame, seg);
        els[first].Joint = new JointSpec { Type = JointType.Fixed, On = anchor };
    }

    /// <summary>A socket's rounds' store moved in along the skin's normal until all of it is under the skin (it is laid along the skin's tangent beside the socket's room, which a curved hull falls away from).</summary>
    private static void StoreUnder(HullBody h, Element s, DesignScene.Place w)
    {
        double[] D(Vector3 v) => [v.X, v.Y, v.Z];
        var sink = DesignSocketPads.SinkUnder(h, D(s.BoxMin), D(s.BoxMax), w.Y, StoreSkinClear);
        if (sink <= 0)
            return;
        var move = -V(w.Y) * (float)sink;
        (s.BoxMin, s.BoxMax, s.StoreAt) = (s.BoxMin + move, s.BoxMax + move, s.StoreAt + move);
    }

    private const double StoreSkinClear = 0.05; // m: a socket's store's corners under the skin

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

    /// <summary>This file's kinds: the drives and the RCS quads (by piece kind), and the thrust and flight functions.</summary>
    private static void RegisterPieces(KindTable k)
    {
        // (the drives are the game's engines, DesignParts.Engines.cs; the RCS quads and Landing legs its parts, DesignParts.Real.cs: brief E)
        // (the seat, the Life support unit, its Oxygen tanks and the Suit locker are the game's own parts: DesignRealParts, DesignParts.Real.cs)
        foreach (var f in DesignFurnishings.All)
            if (DesignFurnishings.Oxygen(f.Name) > 0)
                k.Piece(f.Name, (in PieceAt a) => (a.E.Fn, a.E.Oxygen) = ("garden", (float)(DesignFurnishings.Oxygen(a.P.Kind) * a.P.Size * a.P.Size))); // (its plants make oxygen: ShipAir.cs)
        k.Fn("garden", e =>
        {
            var d = AirStart("Life Support Unit");
            (d.Air, d.AirHolds, d.AirMakes) = (AirPart.Garden, 0, e.Oxygen * ShipAir.PerPersonMinute);
            return d;
        });
        k.Fn("flight", FlightStart);
    }

    // ---- Landing legs and the boarding ladder's drop ---------------------------------------------------------------------------

    // A Landing leg is the game's leg pod kit (DesignParts.Real.cs, brief E): its gear key, legs and feet are a leg pod's (ConstructDoors).
    // The boarding hatch's ladder as the piece draws it: up to 2.2 m of well, to the floor over it (PieceKinds.BoardingHatch); its drop's rails just outside the well's
    // ladder's (x 0.25-0.3) and its rungs a half step off theirs, so nothing lies on a face of the fixed ladder; its foot this high over the ground;
    // each section's run (s).
    private const float DropFootClear = 0.35f, DropSeconds = 1.5f;
    private const int MaxDropSections = 6; // (past the piece's 1 to 3 when its well is too shallow for them to reach the ground)

    /// <summary>A leg pod's legs' way up or down (the part kit's LegPodParts: its strut's and carriage's "seconds").</summary>
    public const float LegSeconds = 3.5f;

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
                // (the pod's top on its pad, the pad's top as DesignParts.Real.cs stands it: on a slope a deep pad's under the skin's lowest point;
                // its foot's sole the kit's standing reach under that: DesignRealParts.LegReach)
                var w = DesignScene.Where(h, p);
                if (DesignRealParts.Of(p.Kind) is not { } r || DesignRealParts.PartOf(p) is not { } part || DesignRealParts.Bounds(part) is not { } b)
                    continue;
                var top = DesignRealParts.Stand(r, w, b.Min, b.Max).Lift;
                var y = (float)(w.O[1] - w.Y[1] * p.Recess + DesignCatalogue.Axes(w).Y[1] * (top + DesignRealParts.LegReach(p)));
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

    /// <summary>
    /// The flight computer: a design with thrust and a seat gets one Flight Stabilizer of its own (a hidden element inside its helm, else its
    /// first seat), so the helm flies it with nothing wired: it finds the drives and the nozzles as it finds any thrusters.
    /// </summary>
    private static void Flight(List<Element> els)
    {
        if (!els.Any(x => x.Fn == "thrust" || x.RealThrust)) // (a design's drives, or an engine's bell: DesignParts.Engines.cs)
            return;
        var seat = els.FindIndex(x => x.Fn == "seat" && x.Role == "Helm");
        if (seat < 0)
            seat = els.FindIndex(x => x.Fn == "seat");
        if (seat < 0)
            return;
        var at = ((els[seat].BoxMin + els[seat].BoxMax) * 0.5f) with { Y = els[seat].BoxMin.Y + 0.2f };
        els.Add(new Element { Id = "flight", Kind = "flight", Name = "flight computer", Fn = "flight", Kg = FlightKg, BoxMin = at - new Vector3(0.08f), BoxMax = at + new Vector3(0.08f) });
        Weld(els, seat, els.Count - 1);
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
