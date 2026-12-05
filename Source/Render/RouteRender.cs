using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Draws the routed links (decision 20; docs/sandbox/CONSTRUCTS.md, "Routed links"): every segment of every link is one
/// segment piece of its type stretched between its two points, and every bend one elbow piece, all instanced (one batch:
/// <see cref="Renderer.BeginBatch"/>). Data: a small flat cable; power: a larger flat cable with a stripe; pipes: a
/// round pipe (two boxes turned 45 degrees about it) in one neutral look for every fluid, with a flange ring at each end of
/// every section (so at its nodes); shafts: a round steel shaft
/// with a U joint at each bend; chutes: a square duct with rims. A cut segment shows two broken stubs (a power cable
/// sparks). Links are always drawn; data and power are dimmer unless the linking tool
/// is out. The linking tool's preview (the link being routed, green or red) and "highlight all" draw on top of the parts.
/// </summary>
public static partial class RouteRender
{
    public static int LastSegments { get; private set; } // (the self-test)
    public static int LastBellows { get; private set; } // (flexible sections drawn; the self-test)

    // The linking tool's preview (Program.SandboxLinks.cs fills it): rest-frame points and their segments on PreviewBody.
    public static Construct? PreviewBody;
    public static readonly Vector3[] PreviewPts = new Vector3[Construct.MaxNodesPerRoute + 3];
    public static readonly byte[] PreviewSeg = new byte[Construct.MaxNodesPerRoute + 3];
    public static int PreviewCount;
    public const int PreviewTail = 128; // the overlay shows this many of the last segments
    public static bool PreviewOk;
    public static RouteType PreviewType;
    public static int PreviewFrom; // the segments from this one on show the state too (0: only the last): an auto-route's whole run
    public static bool PreviewBusy; // an auto-route still being searched for: neither green nor red yet
    public static float PreviewWidth; // a conveyor's ghost: the bed it will be laid at (m; 0: a line)
    public static Construct? SizeBody; // a conveyor being sized with the wheel: drawn at the new width before the server hears it
    public static int SizeRoute = -1;
    public static float SizeW;
    public static bool Highlight; // every link bright and through the parts (the edit ring's "highlight all")
    public static Construct? AimBody; // the link under the crosshair (outlined)
    public static int AimRoute = -1;

    private static readonly Matrix4x4[] SegFrames = new Matrix4x4[Construct.MaxJoints + 1];

    public static void ClearPreview()
    {
        PreviewBody = null;
        PreviewCount = 0;
        AimBody = null;
        AimRoute = -1;
    }

    /// <summary>
    /// A straight data cable from part to part (no nodes, not a branch) on an anchored build: wired in the walls, so drawn only
    /// while the linking tool is out, as wires were before routed links. A building's light switch wired to its lamps no
    /// longer strings a cable across the room in mid air (the colony's canteen, 2026-11-14). A cable routed through nodes,
    /// and every cable on a vehicle, is drawn as always.
    /// </summary>
    public static bool Concealed(Construct c, in CRoute r) => r.Parent == CRoute.NoParent && (r.Type == RouteType.Data && r.Count == 0 && (c.Anchored || r.From < c.PartCount && DesignParts.IsDesign(c.DefOf(r.From)))
        || DesignParts.HiddenChute(c, r) // (and a design's chutes from its terminals to its stores: DesignParts.Storage.cs)
        || DesignParts.HiddenFeed(c, r)); // (and each module socket's feed from its hidden store under the skin: DesignParts.Turrets.cs)
    // (a ship design's wires, its guns' and lamps' from the helm through hidden relays, run in its walls: a straight line through the hull otherwise)

    /// <summary>Every link of every construct (lit, instanced).</summary>
    public static void Draw(Renderer gfx, ConstructWorld world, float alpha, bool blendTicks)
    {
        var n = 0;
        LastBellows = 0;
        PadLanding.Hook(); // (once: loose pieces a pad takes in slide into their place)
        gfx.BeginBatch();
        foreach (var c in world.Bodies)
        {
            if (c.RouteCount == 0 && c.PieceRackCount == 0 && c.ToolRackCount == 0)
                continue;
            var sight = ConstructRender.LinkSight(gfx, c, blendTicks ? Vector3.Lerp(c.PrevPos, c.Pos, alpha) : c.Pos, blendTicks ? Quaternion.Slerp(c.PrevRot, c.Rot, alpha) : c.Rot);
            if (sight < 0f)
                continue; // (out of view or far off: ConstructRenderCull.cs)
            var thinFar = sight > ConstructRender.ThinLinkDistance;
            Frames(c, alpha, blendTicks);
            if (c.ToolRackCount > 0)
                DrawToolRacks(gfx, c);
            if (c.PieceRackCount > 0)
                DrawRacks(gfx, world, c);
            if (c.PieceRackCount > 0 && world.Designs.Count > 0)
                DrawPlinths(gfx, world, c);
            if (c.PieceRackCount > 0)
                DrawBays(gfx, world, c);
            for (var k = 0; k < c.RouteCount; k++)
            {
                ref var r = ref c.Routes[k];
                if (Concealed(c, r) && !ConstructRender.ShowWires)
                    continue; // (wired in the walls: seen with the linking tool)
                if (thinFar && r.Type is RouteType.Data or RouteType.Power)
                    continue; // (a cable under a pixel wide from here)
                if (r.Type == RouteType.Conveyor && (r.Count == 2 && RollerRuns.IsRun(c, k) || RollerRuns.IsCrossing(c, k)))
                    continue; // (a Roller Tile run's conveyor, or a turntable field's crossing: its tiles' rollers are its bed, RollerRuns.cs)
                var radius = ConstructRoutes.Radius(r.Type);
                var a = At(c, k, -1);
                var dirPrev = Vector3.Zero;
                var curves = r.Type is RouteType.Conveyor or RouteType.Chute or RouteType.Belt; // (vertical curves: RouteCurves, the look only)
                var along = 0f; // (a belt: metres along it to this segment's start node)
                var curveW = r.ConvW / 100f; // (the curve's radius from the link's own width, as the riders' pose takes it)
                var tStart = 0f; // the curve at this segment's start (set by the one before)
                var b = curves ? At(c, k, 0) : default;
                for (var i = 0; i <= r.Count; i++)
                {
                    if (!curves)
                        b = At(c, k, i);
                    var d = b - a;
                    var len = d.Length();
                    var next = curves && i < r.Count ? At(c, k, i + 1) : b;
                    if (len > 1e-4f)
                    {
                        var z = d / len;
                        var cut = ConstructRoutes.SegmentHealth(c, k, i) <= 0;
                        // The curve at this segment's end, when the grade alone changes there (and neither end is cut).
                        var tEnd = 0f;
                        var zNext = Vector3.Zero;
                        if (curves && i < r.Count && !cut && !(c.FlexSectionCount > 0 && (ConstructRoutes.FlexSectionAt(c, k, i) >= 0 || ConstructRoutes.FlexSectionAt(c, k, i + 1) >= 0)))
                        {
                            var dn = next - b;
                            var ln = dn.Length();
                            if (ln > 1e-4f && ConstructRoutes.SegmentHealth(c, k, i + 1) > 0 && !(r.Type == RouteType.Conveyor && (RestShaft(c, k, i, out _) || RestShaft(c, k, i + 1, out _))))
                            {
                                zNext = dn / ln;
                                tEnd = RouteCurves.Tangent(r.Type, curveW, z, len, zNext, ln);
                            }
                        }
                        var sa = a + z * tStart;
                        var sb = b - z * tEnd;
                        var slen = MathF.Max(1e-4f, len - tStart - tEnd);
                        if (r.Type == RouteType.Belt)
                        {
                            var bw = c == SizeBody && k == SizeRoute ? SizeW : r.ConvW / 100f;
                            if (z.Y < -0.99f)
                                Piece(gfx, RouteType.Chute, sa, sb, z, radius, dim: cut, paint: r.Paint); // (a drop off the head into what's below: BulkBelts.Grade)
                            else
                                Belt(gfx, c, r, sa, sb, z, slen, bw, cut, r.Paint, along + tStart, head: i == r.Count || i < r.Count && next.Y < b.Y - 0.3f, tail: i == 0);
                            n++;
                            if (dirPrev != Vector3.Zero && Vector3.Dot(dirPrev, z) < 0.9998f && tStart <= 0f)
                                ConveyorElbow(gfx, a, dirPrev, z, bw + 0.08f, r.Paint); // (a level turn: a plate under it and the outer stringers closing it)
                            if (tEnd > 0f)
                                Curve(gfx, r.Type, b, z, zNext, tEnd, bw, radius, r.Paint);
                            along += len;
                            dirPrev = z;
                            tStart = tEnd;
                            a = b;
                            b = next;
                            continue;
                        }
                        if (r.Type == RouteType.Conveyor)
                        {
                            var bed = c == SizeBody && k == SizeRoute ? SizeW : r.ConvW / 100f;
                            var shaft = RestShaft(c, k, i, out var rising);
                            if (shaft)
                            {
                                // A straight vertical segment: a lift shaft (Sean, 2026-11-23), its ends dressed where no shaft joins on.
                                var nextShaft = i < r.Count && RestShaft(c, k, i + 1, out _);
                                var prevShaft = i > 0 && RestShaft(c, k, i - 1, out _);
                                Shaft(gfx, sa, sb, rising ? z : -z, rising, slen, bed, cut, r.Paint, ShaftFacing(c, k, i), prevShaft, nextShaft);
                            }
                            else
                                Conveyor(gfx, sa, sb, z, slen, bed, cut, r.Paint);
                            n++;
                            if (dirPrev != Vector3.Zero && Vector3.Dot(dirPrev, z) < 0.9998f && tStart <= 0f && !shaft && !(i > 0 && RestShaft(c, k, i - 1, out _)))
                                ConveyorElbow(gfx, a, dirPrev, z, bed, r.Paint); // (a shaft's foot and head close its joins)
                            if (tEnd > 0f)
                                Curve(gfx, r.Type, b, z, zNext, tEnd, bed, radius, r.Paint);
                            dirPrev = z;
                            tStart = tEnd;
                            a = b;
                            b = next;
                            continue;
                        }
                        if (curves && !cut && !(c.FlexSectionCount > 0 && ConstructRoutes.FlexSectionAt(c, k, i) >= 0))
                        {
                            // A chute: the duct straight between its curves, the curves drawn round.
                            Piece(gfx, r.Type, sa, sb, z, radius, dim: false, paint: r.Paint);
                            n++;
                            if (dirPrev != Vector3.Zero && Vector3.Dot(dirPrev, z) < 0.9998f && tStart <= 0f)
                                Elbow(gfx, r.Type, a, dirPrev, z, radius, r.Paint);
                            if (tEnd > 0f)
                                Curve(gfx, r.Type, b, z, zNext, tEnd, 0f, radius, r.Paint);
                            dirPrev = z;
                            tStart = tEnd;
                            a = b;
                            b = next;
                            continue;
                        }
                        tStart = 0f;
                        if (ConstructRoutes.SegmentBuried(c, k, i))
                        {
                            // (in a wall: hidden; the linking tool shows it through the wall, DrawOverlay)
                            dirPrev = Vector3.Zero;
                            a = b;
                            continue;
                        }
                        if (cut)
                        {
                            // Two stubs with a gap between them.
                            var gap = MathF.Min(0.12f, len * 0.3f);
                            var half = (len - gap) * 0.5f;
                            Piece(gfx, r.Type, a, a + z * half, z, radius, dim: true, paint: r.Paint);
                            Piece(gfx, r.Type, b - z * half, b, z, radius, dim: true, paint: r.Paint);
                            if (r.Type == RouteType.Power && c.Charge > 0 && ((int)(ConstructRender.Now * 23) + k) % 3 == 0)
                                gfx.Draw(Matrix4x4.CreateScale(0.04f) * Matrix4x4.CreateTranslation(a + z * (half + gap * 0.5f)), new Vector3(1f, 0.9f, 0.5f), 1f, mode: 2); // (sparks)
                        }
                        else if (c.FlexSectionCount > 0 && ConstructRoutes.FlexSectionAt(c, k, i) is var flex and >= 0)
                            Bellows(gfx, c, flex, a, b, radius, r.Paint);
                        else
                            Piece(gfx, r.Type, a, b, z, radius, dim: r.Type is RouteType.Data or RouteType.Power && !ConstructRender.ShowWires, paint: r.Paint);
                        if (i == r.Count && !cut && ConstructRoutes.IsHalfShaft(c, r))
                            Plunge(gfx, a, b, z, len, radius);
                        n++;
                        if (dirPrev != Vector3.Zero && Vector3.Dot(dirPrev, z) < 0.9998f)
                            Elbow(gfx, r.Type, a, dirPrev, z, radius, r.Paint);
                        dirPrev = z;
                    }
                    else
                        tStart = 0f;
                    a = b;
                    if (curves)
                        b = next;
                }
            }
            if (c.ConveyedCount > 0)
                DrawRiders(gfx, world, c);
        }
        (ConstructRender.FrameAlpha, ConstructRender.FrameBlend) = (alpha, blendTicks); // (the arms below are posed on their part as it is drawn: ConstructRender.PartDrawn)
        if (world.LiftBodies.Count > 0 || world.Bodies.Count > 0)
            LifterRender.Draw(gfx, world); // (Loader Arms: the boom, the hand and the piece on its move)
        ClampArmRender.Draw(gfx, world); // (station berths' clamp arms: the boom and head where each reaches)
        StationRender.Draw(gfx, world); // (Building Stations: the runway, a bridge an arm and the mast lamps: StationRender.cs)
        ExtruderRender.Draw(gfx, world); // (Extruders: the silo's level glass, and on Die Blocks the billet press over them: ExtruderRender.cs)
        BakeOvenRender.Draw(gfx, world); // (Bake Ovens: the hood and its screws over the blocks: BakeOvenRender.cs)
        SmelterRender.Draw(gfx, world); // (Smelters: stacks, the charging belt, the hot-blast mains, the runner and its taps, the pigs: SmelterRender.cs)
        FoundryRender.Draw(gfx, world); // (Foundries: the crucibles tipping to pour, the launder, the moulds, the hood and its stack: FoundryRender.cs)
        SawmillRender.Draw(gfx, world); // (Sawmills: the band headrigs and their wheels, the carriages and logs, the plank chain and Stackers, the sawdust ducts: SawmillRender.cs)
        BreakerRender.Draw(gfx, world); // (Scrap Breakers: the merged shredders' rotors, the belts, the funnel skirt, the wreck sinking: BreakerRender.cs)
        PanelFormerRender.Draw(gfx, world); // (Panel Formers with corner masts: the deep head, its boosters and lamps: PanelFormerRender.cs)
        AssemblerRender.Draw(gfx, world); // (Assemblers with a bed: the runway, a bridge and arm a working place, the part filling in: AssemblerRender.cs)
        GantryRender.Draw(gfx, world); // (Shell Gantries' five arms, at rest or on a swap: GantryRender.cs)
        ShellPodRender.Draw(gfx, world); // (shell pods' lids, frames and the shells folding in or out: ShellPodRender.cs)
        UseFrameRender.Draw(gfx, world, gfx.CameraPosition); // (the selector out: frames round sub-blueprint uses)
        gfx.EndBatch();
        LastSegments = n;
    }

    // ---- Conveyors (ConstructConveyor.cs): a roller bed the link's set width, and the pieces riding it -----------------

    private static readonly Vector3 ConvRail = new(0.21f, 0.33f, 0.42f), ConvRoller = new(0.66f, 0.68f, 0.7f), ConvPlate = new(0.17f, 0.18f, 0.19f), ConvMark = new(0.95f, 0.66f, 0.1f);
    private const float RollerPitch = 0.3f, MarkPitch = 1.5f;

    /// <summary>
    /// One conveyor segment from <paramref name="a"/> to <paramref name="b"/> (the line is the rollers' top less 5 mm): a dark
    /// under-plate, a side rail each side in the paint (steel blue by default), steel rollers across between them every
    /// 0.3 m and amber chevrons on the rails' tops pointing the way the pieces go. A cut segment draws two dim stubs.
    /// </summary>
    private static void Conveyor(Renderer gfx, Vector3 a, Vector3 b, Vector3 z, float len, float width, bool cut, uint paint)
    {
        var basis = Basis(z);
        var x = new Vector3(basis.M11, basis.M12, basis.M13);
        var y = new Vector3(basis.M21, basis.M22, basis.M23);
        var dim = cut ? 0.5f : 1f;
        var rail = (paint != 0 ? ConstructPaint.ToVector(paint) : ConvRail) * dim;
        if (cut)
        {
            var gap = MathF.Min(0.3f, len * 0.3f);
            var half = (len - gap) * 0.5f;
            Bed(gfx, basis, x, y, a + z * (half * 0.5f), half, width, rail, dim);
            Bed(gfx, basis, x, y, b - z * (half * 0.5f), half, width, rail, dim);
            return;
        }
        Bed(gfx, basis, x, y, (a + b) * 0.5f, len, width, rail, dim);
        // Rollers across, from half a pitch in (they don't meet the next segment's at a node).
        var roller = Matrix4x4.CreateScale(width - 0.01f, 0.05f, 0.05f) * basis;
        for (var s = RollerPitch * 0.5f; s < len; s += RollerPitch)
            gfx.Draw(roller * Matrix4x4.CreateTranslation(a + z * s + y * 0.03f), ConvRoller);
        // Chevrons on each rail's top, the tip ahead.
        var side = width * 0.5f + 0.03f;
        var left = Matrix4x4.CreateScale(0.012f, 0.01f, 0.07f) * Matrix4x4.CreateRotationY(0.5f) * basis;
        var right = Matrix4x4.CreateScale(0.012f, 0.01f, 0.07f) * Matrix4x4.CreateRotationY(-0.5f) * basis;
        for (var s = MathF.Min(MarkPitch * 0.5f, len * 0.5f); s < len; s += MarkPitch)
            for (var e = -1; e <= 1; e += 2)
            {
                var at = a + z * s + x * (side * e) + y * 0.0555f;
                gfx.Draw(left * Matrix4x4.CreateTranslation(at - x * 0.0145f), ConvMark);
                gfx.Draw(right * Matrix4x4.CreateTranslation(at + x * 0.0145f), ConvMark);
            }
    }

    private static readonly Vector3 ShaftChain = new(0.1f, 0.1f, 0.11f), ShaftMotor = new(0.24f, 0.26f, 0.27f);
    private const float ShaftRail = 0.08f, ShaftDeep = 0.16f, ShaftLugPitch = 0.5f, ShaftFlangePitch = 1f;

    /// <summary>How far a shaft's mast rails' middles stand out from its line, either side, for a link <paramref name="width"/> wide.</summary>
    private static float ShaftSide(float width) => width * 0.5f + 0.074f; // (the masts' inner faces 4 mm past a joining bed's plate: no shared plane)

    /// <summary>
    /// A straight vertical conveyor segment (<see cref="ConstructConveyor.IsShaft"/>) drawn as a lift (Sean, 2026-11-23): two mast rails
    /// in the paint either side of the line, open front and back so long pieces pass, each with a dark chain and lugs on its inner face,
    /// stiffener flanges on its outer face and amber chevrons up its front and back faces pointing the way. Where no shaft joins on, a
    /// foot plate under the lower end and a drive housing on the upper end. The riders go up level on carriages (DrawRiders).
    /// <paramref name="facing"/> is the level way the shaft faces (its riders' way, <see cref="ShaftFacing"/>); the mast rails stand
    /// across it, where a roller bed's side rails run, so a bed comes in between them.
    /// </summary>
    private static void Shaft(Renderer gfx, Vector3 a, Vector3 b, Vector3 up, bool rising, float len, float width, bool cut, uint paint, Vector3 facing, bool prevShaft, bool nextShaft)
    {
        var z = rising ? up : -up; // (the way the pieces go)
        var x = Vector3.Cross(up, facing);
        x = x.LengthSquared() > 1e-6f ? Vector3.Normalize(x) : Vector3.UnitX;
        var y = Vector3.Cross(z, x); // (the front or back: the frame's handedness kept)
        var basis = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        var dim = cut ? 0.5f : 1f;
        var rail = (paint != 0 ? ConstructPaint.ToVector(paint) : ConvRail) * dim;
        var side = ShaftSide(width);
        var lower = rising ? a : b;
        var upper = rising ? b : a;
        var footFree = rising ? !prevShaft : !nextShaft;
        var headFree = rising ? !nextShaft : !prevShaft;
        // The mast rails: from just under the foot (or the shaft below) to over the head (or the shaft above).
        var bottom = footFree ? -0.13f : 0f;
        var top = headFree ? 0.22f : 0f;
        var railLen = len + (footFree ? 0.13f : 0f) + (headFree ? 0.22f : 0f);
        var railMid = (lower + upper) * 0.5f + up * ((top + bottom) * 0.5f);
        if (cut)
        {
            // Two dim stubs with a gap between them.
            var gap = MathF.Min(0.3f, len * 0.3f);
            var half = (len - gap) * 0.5f;
            for (var e = -1; e <= 1; e += 2)
            {
                gfx.Draw(Matrix4x4.CreateScale(ShaftRail, ShaftDeep, half) * basis * Matrix4x4.CreateTranslation(a + z * (half * 0.5f) + x * (side * e)), rail);
                gfx.Draw(Matrix4x4.CreateScale(ShaftRail, ShaftDeep, half) * basis * Matrix4x4.CreateTranslation(b - z * (half * 0.5f) + x * (side * e)), rail);
            }
            return;
        }
        var chain = Matrix4x4.CreateScale(0.02f, 0.05f, railLen) * basis;
        var lug = Matrix4x4.CreateScale(0.03f, 0.07f, 0.05f) * basis;
        var flange = Matrix4x4.CreateScale(0.034f, ShaftDeep + 0.04f, 0.05f) * basis;
        for (var e = -1; e <= 1; e += 2)
        {
            gfx.Draw(Matrix4x4.CreateScale(ShaftRail, ShaftDeep, railLen) * basis * Matrix4x4.CreateTranslation(railMid + x * (side * e)), rail);
            gfx.Draw(chain * Matrix4x4.CreateTranslation(railMid + x * ((side - ShaftRail * 0.5f - 0.012f) * e)), ShaftChain);
            for (var s = ShaftLugPitch * 0.5f; s < len; s += ShaftLugPitch)
                gfx.Draw(lug * Matrix4x4.CreateTranslation(lower + up * s + x * ((side - ShaftRail * 0.5f - 0.035f) * e)), ShaftChain);
            for (var s = ShaftFlangePitch * 0.5f; s < len; s += ShaftFlangePitch)
                gfx.Draw(flange * Matrix4x4.CreateTranslation(lower + up * s + x * ((side + ShaftRail * 0.5f + 0.015f) * e)), ConvPlate);
        }
        // Chevrons up (or down) the rails' front and back faces, the tip ahead.
        var left = Matrix4x4.CreateScale(0.012f, 0.01f, 0.07f) * Matrix4x4.CreateRotationY(0.5f) * basis;
        var right = Matrix4x4.CreateScale(0.012f, 0.01f, 0.07f) * Matrix4x4.CreateRotationY(-0.5f) * basis;
        for (var s = MathF.Min(MarkPitch * 0.5f, len * 0.5f); s < len; s += MarkPitch)
            for (var e = -1; e <= 1; e += 2)
                for (var f = -1; f <= 1; f += 2)
                {
                    var at = a + z * s + x * (side * e) + y * ((ShaftDeep * 0.5f + 0.0055f) * f);
                    gfx.Draw(left * Matrix4x4.CreateTranslation(at - x * 0.0145f), ConvMark);
                    gfx.Draw(right * Matrix4x4.CreateTranslation(at + x * 0.0145f), ConvMark);
                }
        if (footFree)
        {
            // The foot: a plate under the lower end (under a bed coming in: its plate's underside is 9 cm under the line).
            gfx.Draw(Matrix4x4.CreateScale(side * 2f + 0.2f, ShaftDeep + 0.24f, 0.04f) * basis * Matrix4x4.CreateTranslation(lower - up * 0.115f), ConvPlate);
        }
        if (headFree)
        {
            // The head: a cap on each mast's outer side at its top, a drive housing on one mast with its motor drum.
            gfx.Draw(Matrix4x4.CreateScale(0.05f, ShaftDeep + 0.03f, 0.06f) * basis * Matrix4x4.CreateTranslation(upper + up * 0.19f + x * (side + ShaftRail * 0.5f + 0.022f)), ConvPlate);
            gfx.Draw(Matrix4x4.CreateScale(0.05f, ShaftDeep + 0.03f, 0.06f) * basis * Matrix4x4.CreateTranslation(upper + up * 0.19f - x * (side + ShaftRail * 0.5f + 0.022f)), ConvPlate);
            var housing = upper + up * 0.05f + x * (side + ShaftRail * 0.5f + 0.11f);
            gfx.Draw(Matrix4x4.CreateScale(0.18f, ShaftDeep + 0.1f, 0.3f) * basis * Matrix4x4.CreateTranslation(housing), ShaftMotor);
            gfx.Draw(Matrix4x4.CreateScale(0.11f, ShaftDeep - 0.02f, 0.16f) * basis * Matrix4x4.CreateTranslation(housing + x * 0.135f), rail);
            gfx.Draw(Matrix4x4.CreateScale(0.012f, 0.06f, 0.06f) * basis * Matrix4x4.CreateTranslation(housing + x * 0.199f + up * 0.04f), ConvMark);
        }
    }

    /// <summary>
    /// Whether segment <paramref name="i"/> of a conveyor is a shaft, judged in its rest frame as the riders' pose is (a tilted ship's
    /// shaft stays one), and whether it rises.
    /// </summary>
    private static bool RestShaft(Construct c, int route, int i, out bool rising)
    {
        var d = ConstructRoutes.LivePoint(c, route, i, out _) - ConstructRoutes.LivePoint(c, route, i - 1, out _);
        var len = d.Length();
        rising = d.Y > 0;
        return len > 1e-4f && ConstructConveyor.IsShaft(d / len);
    }

    /// <summary>A shaft segment's level facing in the world this frame (<see cref="ConstructConveyor.ShaftFacing"/>, from the rest frame).</summary>
    private static Vector3 ShaftFacing(Construct c, int route, int i)
    {
        var count = c.Routes[route].Count;
        ConstructRoutes.LivePoint(c, route, i, out var seg);
        var f = Vector3.UnitZ;
        var found = false;
        for (var j = i - 1; j >= 0 && !found; j--)
            found = ConstructConveyor.LevelWay(ConstructRoutes.LivePoint(c, route, j - 1, out _), ConstructRoutes.LivePoint(c, route, j, out _), out f);
        for (var j = i + 1; j <= count && !found; j++)
            found = ConstructConveyor.LevelWay(ConstructRoutes.LivePoint(c, route, j - 1, out _), ConstructRoutes.LivePoint(c, route, j, out _), out f);
        if (!found)
            f = Vector3.UnitZ;
        var w = Vector3.TransformNormal(f, SegFrames[seg >= 0 && seg <= c.JointCount && seg <= Construct.MaxJoints ? seg : 0]);
        return w.LengthSquared() > 1e-8f ? Vector3.Normalize(w) : Vector3.UnitZ;
    }

    /// <summary>The carriage a rider in a shaft goes up on: a deck under it to the mast rails' guides, and a frame under the deck.</summary>
    private static void Carriage(Renderer gfx, Matrix4x4 level, Vector3 line, float width, float along)
    {
        var deep = Math.Clamp(along * 0.6f, 0.3f, ShaftDeep + 0.2f);
        var side = ShaftSide(width);
        var reach = (side - ShaftRail * 0.5f - 0.055f) * 2f; // (short of the lugs on the chains)
        var up = new Vector3(level.M21, level.M22, level.M23);
        gfx.Draw(Matrix4x4.CreateScale(reach, 0.035f, deep) * level * Matrix4x4.CreateTranslation(line + up * (ConstructConveyor.BedTop - 0.0225f)), ConvRoller);
        gfx.Draw(Matrix4x4.CreateScale(reach - 0.08f, 0.06f, 0.06f) * level * Matrix4x4.CreateTranslation(line + up * (ConstructConveyor.BedTop - 0.07f)), ConvPlate);
    }

    /// <summary>A conveyor's under-plate and side rails over <paramref name="len"/> about <paramref name="mid"/>.</summary>
    private static void Bed(Renderer gfx, Matrix4x4 basis, Vector3 x, Vector3 y, Vector3 mid, float len, float width, Vector3 rail, float dim)
    {
        var side = width * 0.5f + 0.03f;
        gfx.Draw(Matrix4x4.CreateScale(width + 0.06f, 0.03f, len) * basis * Matrix4x4.CreateTranslation(mid - y * 0.075f), ConvPlate * dim);
        gfx.Draw(Matrix4x4.CreateScale(0.06f, 0.14f, len) * basis * Matrix4x4.CreateTranslation(mid + x * side - y * 0.02f), rail);
        gfx.Draw(Matrix4x4.CreateScale(0.06f, 0.14f, len) * basis * Matrix4x4.CreateTranslation(mid - x * side - y * 0.02f), rail);
    }

    /// <summary>A conveyor's bend: a turn plate under both beds, its top just under the rails'.</summary>
    private static void ConveyorElbow(Renderer gfx, Vector3 at, Vector3 from, Vector3 to, float width, uint paint)
    {
        // A corner: the under-plate square with the way in, and the two outer rails closing it (route-ends: no diamond over the turn).
        var rail = paint != 0 ? ConstructPaint.ToVector(paint) : ConvRail;
        var basis = Basis(from);
        var y = new Vector3(basis.M21, basis.M22, basis.M23);
        var side = width * 0.5f + 0.03f;
        gfx.Draw(Matrix4x4.CreateScale(width + 0.06f, 0.03f, width + 0.06f) * basis * Matrix4x4.CreateTranslation(at - y * 0.075f), ConvPlate);
        if (Vector3.Dot(from, to) > 0.7f)
            return; // (a slight bend: the beds meet)
        var across = to - from * Vector3.Dot(to, from);
        if (across.LengthSquared() < 1e-6f)
            return;
        across = Vector3.Normalize(across);
        var outer = Matrix4x4.CreateScale(0.06f, 0.14f, width + 0.12f);
        gfx.Draw(outer * Basis(across) * Matrix4x4.CreateTranslation(at + from * side - y * 0.02f), rail); // (ahead of the way in)
        gfx.Draw(outer * basis * Matrix4x4.CreateTranslation(at - across * side - y * 0.02f), rail); // (behind the way out)
    }

    /// <summary>
    /// A vertical curve (<see cref="RouteCurves"/>) at <paramref name="node"/>: a few short straight pieces along it, a conveyor's bed with a
    /// roller each, a chute's duct. The pieces overlap a centimetre at their joints so the crest shows no gap; each is a few mm fatter or
    /// thinner than its neighbours (and than the straight beds either side) so no two faces share a plane (z-fighting rule).
    /// </summary>
    private static void Curve(Renderer gfx, RouteType type, Vector3 node, Vector3 dIn, Vector3 dOut, float t, float width, float radius, uint paint)
    {
        var pieces = RouteCurves.Pieces(dIn, dOut);
        RouteCurves.At(node, dIn, dOut, t, 0f, out var p0, out _);
        var rail = paint != 0 ? ConstructPaint.ToVector(paint) : ConvRail;
        var chute = paint != 0 ? ConstructPaint.ToVector(paint) : Colour(type);
        for (var j = 0; j < pieces; j++)
        {
            RouteCurves.At(node, dIn, dOut, t, (j + 1f) / pieces, out var p1, out _);
            var d = p1 - p0;
            var len = d.Length();
            if (len > 1e-4f)
            {
                var z = d / len;
                var fat = (j & 1) == 0 ? 0.004f : 0.008f;
                var mid = (p0 + p1) * 0.5f;
                var basis = Basis(z);
                if (type == RouteType.Belt)
                {
                    // A belt over a crest or a dip: its stringers and the belt, flat (the trough's wings would cross at the joints).
                    var x = new Vector3(basis.M11, basis.M12, basis.M13);
                    var y = new Vector3(basis.M21, basis.M22, basis.M23);
                    var steel = paint != 0 ? ConstructPaint.ToVector(paint) : BeltStringer;
                    var side = width * 0.5f + 0.07f;
                    var l = len + 0.02f;
                    gfx.Draw(Matrix4x4.CreateScale(0.07f + fat, 0.16f + fat, l) * basis * Matrix4x4.CreateTranslation(mid + x * side - y * 0.16f), steel);
                    gfx.Draw(Matrix4x4.CreateScale(0.07f + fat, 0.16f + fat, l) * basis * Matrix4x4.CreateTranslation(mid - x * side - y * 0.16f), steel);
                    gfx.Draw(Matrix4x4.CreateScale(width - 0.01f + fat, 0.014f, l) * basis * Matrix4x4.CreateTranslation(mid + y * 0.004f), BeltRubber);
                }
                else if (type == RouteType.Conveyor)
                {
                    var x = new Vector3(basis.M11, basis.M12, basis.M13);
                    var y = new Vector3(basis.M21, basis.M22, basis.M23);
                    var side = width * 0.5f + 0.03f;
                    var l = len + 0.02f;
                    gfx.Draw(Matrix4x4.CreateScale(width + 0.06f + fat, 0.03f + fat, l) * basis * Matrix4x4.CreateTranslation(mid - y * 0.075f), ConvPlate);
                    gfx.Draw(Matrix4x4.CreateScale(0.06f + fat, 0.14f + fat, l) * basis * Matrix4x4.CreateTranslation(mid + x * side - y * 0.02f), rail);
                    gfx.Draw(Matrix4x4.CreateScale(0.06f + fat, 0.14f + fat, l) * basis * Matrix4x4.CreateTranslation(mid - x * side - y * 0.02f), rail);
                    gfx.Draw(Matrix4x4.CreateScale(width - 0.01f, 0.05f, 0.05f) * basis * Matrix4x4.CreateTranslation(mid + y * 0.03f), ConvRoller);
                }
                else
                    gfx.Draw(Matrix4x4.CreateScale(radius * 2f + fat, radius * 2f + fat, len + 0.02f) * basis * Matrix4x4.CreateTranslation(mid), chute);
            }
            p0 = p1;
        }
    }

    /// <summary>
    /// The pieces riding a body's conveyors, at true size, each moved on from its last known front at the conveyor's speed
    /// (no further than its link's end or the piece ahead), on the segment its middle is over. Allocates nothing.
    /// </summary>
    private static void DrawRiders(Renderer gfx, ConstructWorld world, Construct c)
    {
        var elapsed = (float)Math.Clamp(ConstructConveyor.Clock - c.ConveyedStamp, 0, 0.25);
        Span<float> tail = stackalloc float[Construct.MaxRoutes];
        ConstructConveyor.Tails(c, tail);
        var prevRoute = -1;
        var prevBack = 0f;
        var routeLen = 0f;
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            ref var r = ref c.Conveyed[i];
            var k = r.Route;
            if (k >= c.RouteCount || c.Routes[k].Type != RouteType.Conveyor || ConstructParts.Get(r.Def) is not { } d)
                continue;
            var lead = k != prevRoute;
            if (lead)
                routeLen = ConstructConveyor.Length(c, k);
            ConstructConveyor.Size(d, out _, out _, out var along);
            var limit = k != prevRoute ? routeLen - (tail[k] > 0 ? tail[k] + ConstructConveyor.Gap : 0) : prevBack - ConstructConveyor.Gap;
            var front = MathF.Max(r.At, MathF.Min(r.At + ConstructConveyor.Speed * elapsed, limit));
            prevRoute = k;
            prevBack = front - along;
            ConstructConveyor.Pose(c, k, front - along * 0.5f, d, out var origin, out var rot, out var seg, out var shaft, r.ViaPlus1 - 1, drawn: true);
            var frame = SegFrames[seg >= 0 && seg <= c.JointCount && seg <= Construct.MaxJoints ? seg : 0];
            var m = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(origin) * frame;
            if (lead && PadLanding.PadOf(c, k) is >= 0 and var landPad)
                PadLanding.NoteRider(world, c, landPad, k, r.Def, origin, rot, seg, ConstructConveyor.Clock); // (it slides into its place on the pad once in)
            if (shaft)
            {
                // Up (or down) a lift shaft on a carriage: under the piece's underside, on the line (Pose's own sum backwards).
                var middle = (d.BoundsMin + d.BoundsMax) * 0.5f;
                var line = origin + Vector3.Transform(new Vector3(middle.X, d.BoundsMin.Y - ConstructConveyor.BedTop, middle.Z), rot);
                Carriage(gfx, Matrix4x4.CreateFromQuaternion(rot) * new Matrix4x4(frame.M11, frame.M12, frame.M13, 0, frame.M21, frame.M22, frame.M23, 0, frame.M31, frame.M32, frame.M33, 0, 0, 0, 0, 1),
                    Vector3.Transform(line, frame), c.Routes[k].ConvW / 100f, along);
            }
            var paint = r.Paint != 0 ? ConstructPaint.ToVector(r.Paint) : Vector3.Zero;
            for (var bx = 0; bx < d.Boxes.Length; bx++)
            {
                ref readonly var box = ref d.Boxes[bx];
                if (box.Hidden)
                    continue;
                gfx.Draw(box.Model(0, box.Center) * m, r.Paint != 0 && box.Paintable ? paint : box.Color, shape: box.Shape);
            }
        }
    }

    /// <summary>
    /// What a body's Piece Racks hold, where <see cref="ConstructRackPack"/> packed it, from the store as heard: near a rack
    /// (<see cref="ConstructConveyor.RackDrawNear"/>) every piece at true size, out to <see cref="ConstructConveyor.RackDrawMid"/> every
    /// piece less its boxes too small to see, further one box a column in its first box's colour. Allocates nothing; an empty rack costs a look at its store.
    /// </summary>
    public static ushort BayBody; // the Building Station looked at or with its panel open: its bay is outlined (Program sets it each frame)
    public static int BayPart = -1;
    public static bool BayBad; // ...in red: the blueprint picked doesn't fit
    private static double _bayLookAt;

    /// <summary>The station under the crosshair this frame: its bay is outlined for a moment. Returns a key of its job's state (for the look line's cache).</summary>
    public static long BayLook(Construct c, int part)
    {
        (BayBody, BayPart, _bayLookAt) = (c.Id, part, ConstructConveyor.Clock);
        return c.Parts[part].Station is { } j ? j.Fitted * 31L + j.LinksDone * 7L + (long)j.State * 1009L + j.Note.GetHashCode() : 0;
    }

    /// <summary>The station whose panel is open: outlined while it is (red when the picked blueprint doesn't fit).</summary>
    public static void BayPanel(ushort body, int part, bool bad) => (BayBody, BayPart, BayBad, _bayLookAt) = (body, part, bad, ConstructConveyor.Clock);

    /// <summary>
    /// Building Stations (ConstructStation.cs): the bay's outline (its floor, four posts and its top) while the station is looked
    /// at, its panel is open or a build is on; a flash round the part just fitted; a pulse along the link just laid.
    /// </summary>
    private static void DrawBays(Renderer gfx, ConstructWorld world, Construct c)
    {
        for (var k = 0; k < c.PieceRackCount; k++)
        {
            int part = c.PieceRacks[k];
            if (part >= c.PartCount || !c.DefOf(part).IsBuildStation)
                continue;
            var j = c.Parts[part].Station;
            var building = j is { State: StationState.Costing or StationState.Building };
            var aimed = BayBody == c.Id && BayPart == part && ConstructConveyor.Clock - _bayLookAt < 0.3;
            if (!building && !aimed)
                continue;
            ConstructStation.Bay(c, part, out var floor, out var rot, out var size);
            if (aimed) // (the box only while the station is looked at or its panel is open: a build shows itself by the crane, StationRender)
                DrawBayBox(gfx, j, floor, rot, size);
            if (j == null || world.Get(j.Body) is not { } b)
                continue;
            var now = ConstructConveyor.Clock;
            if (j.SeenFit != j.FitSeq)
                (j.SeenFit, j.FitAt) = (j.FitSeq, now);
            if (j.SeenLink != j.LinkSeq)
                (j.SeenLink, j.LinkAt2) = (j.LinkSeq, now);
            // The part just fitted: a bright shell that shrinks onto it for half a second.
            var age = (float)(now - j.FitAt);
            if (age < 0.5f && j.LastPart < b.PartCount)
            {
                var d = b.DefOf(j.LastPart);
                Freeform.PartWorld(b, j.LastPart, out var pp, out var pr);
                var grow = 1.25f - age * 0.5f;
                gfx.Draw(Matrix4x4.CreateScale((d.BoundsMax - d.BoundsMin) * grow) * Matrix4x4.CreateTranslation((d.BoundsMin + d.BoundsMax) * 0.5f) * Matrix4x4.CreateFromQuaternion(pr) * Matrix4x4.CreateTranslation(pp), new Vector3(1f, 0.85f, 0.35f), 0.45f * (1 - age * 2));
            }
            // The link just laid: a blue pulse that runs its length in a second (a different effect from a part's).
            age = (float)(now - j.LinkAt2);
            if (age < ConstructStation.LinkSeconds && b.RouteCount > 0)
            {
                var route = b.RouteCount - 1;
                Frames(b, 1f, false);
                int n = b.Routes[route].Count;
                var along = age / ConstructStation.LinkSeconds * (n + 1);
                var i = Math.Clamp((int)along, 0, n);
                var at = Vector3.Lerp(At(b, route, i - 1), At(b, route, i), along - i);
                gfx.Draw(Matrix4x4.CreateScale(0.22f) * Matrix4x4.CreateTranslation(at), new Vector3(0.35f, 0.75f, 1f), 0.9f);
                gfx.Draw(Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation(at), new Vector3(0.35f, 0.75f, 1f), 0.3f);
                Frames(c, 1f, false);
            }
        }
    }

    private const float OpenPosts = 1.5f; // m: the corner posts of a bay open to the sky

    /// <summary>A Building Station's bay as an outline: amber looked at, red when the picked blueprint doesn't fit or the job failed, green while a build is on.</summary>
    private static void DrawBayBox(Renderer gfx, StationJob? j, Vector3 floor, Quaternion rot, Vector3 size)
    {
        var building = j is { State: StationState.Costing or StationState.Building };
            var frame = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(floor);
            var colour = BayBad || j is { State: StationState.Failed } ? new Vector3(1f, 0.25f, 0.2f) : building ? new Vector3(0.3f, 1f, 0.45f) : new Vector3(1f, 0.72f, 0.15f);
            const float t = 0.04f;
            var open = ConstructStation.IsOpen(size); // (nothing over the bay: its floor's outline and short corner posts, no lid in the sky)
            if (open)
                size.Y = OpenPosts;
            for (var y = 0; y < (open ? 1 : 2); y++)
            {
                var h = y == 0 ? t * 0.5f + 0.01f : size.Y;
                for (var s = -1; s <= 1; s += 2)
                {
                    gfx.Draw(Matrix4x4.CreateScale(size.X + t, t, t) * Matrix4x4.CreateTranslation(0, h, s * size.Z * 0.5f) * frame, colour, 0.8f);
                    gfx.Draw(Matrix4x4.CreateScale(t, t, size.Z + t) * Matrix4x4.CreateTranslation(s * size.X * 0.5f, h, 0) * frame, colour, 0.8f);
                }
            }
            for (var sx = -1; sx <= 1; sx += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    gfx.Draw(Matrix4x4.CreateScale(t, size.Y, t) * Matrix4x4.CreateTranslation(sx * size.X * 0.5f, size.Y * 0.5f, sz * size.Z * 0.5f) * frame, colour, 0.8f);
    }

    /// <summary>
    /// A Panel Designer's plinth (docs/sandbox/constructs/production.md "Panel Designer"): a small model of the world's newest shared design,
    /// scaled to the plinth, look-only, drawn within 25 m. The part is found by its key once a change of the list (PanelDesigns.cs).
    /// </summary>
    private static void DrawPlinths(Renderer gfx, ConstructWorld world, Construct c)
    {
        if (world.Designs.Count == 0)
            return;
        var eye = gfx.CameraPosition;
        for (var k = 0; k < c.PieceRackCount; k++)
        {
            int part = c.PieceRacks[k];
            if (part >= c.PartCount || c.DefOf(part) is not { PlinthSize: > 0 } rd)
                continue;
            ref var p = ref c.Parts[part];
            var frame = Matrix4x4.CreateFromQuaternion(Rot24.Quat(p.Rot)) * Matrix4x4.CreateTranslation(p.Pos) * SegFrames[p.Seg <= c.JointCount && p.Seg <= Construct.MaxJoints ? p.Seg : 0];
            if (Vector3.DistanceSquared(eye, Vector3.Transform(rd.PlinthAt, frame)) > 25 * 25 || PanelDesigns.Newest(world) is not { } d)
                continue;
            var size = d.BoundsMax - d.BoundsMin;
            var fit = rd.PlinthSize / MathF.Max(0.05f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)));
            var m = Matrix4x4.CreateTranslation(-(d.BoundsMin.X + d.BoundsMax.X) * 0.5f, -d.BoundsMin.Y, -(d.BoundsMin.Z + d.BoundsMax.Z) * 0.5f) * Matrix4x4.CreateScale(fit) * Matrix4x4.CreateTranslation(rd.PlinthAt) * frame;
            for (var bx = 0; bx < d.Boxes.Length; bx++)
            {
                ref readonly var box = ref d.Boxes[bx];
                if (!box.Hidden)
                    gfx.Draw(box.Model(0, box.Center) * m, box.Color, shape: box.Shape);
            }
        }
    }

    /// <summary>
    /// Tool Racks (ToolRacks.cs): the tool's held model on every full hook, its bit down, within <see cref="ToolRackDrawNear"/>. A hook whose
    /// tool a crew member took shows the board's painted outline. Allocates nothing.
    /// </summary>
    private static void DrawToolRacks(Renderer gfx, Construct c)
    {
        var eye = gfx.CameraPosition;
        for (var k = 0; k < c.ToolRackCount; k++)
        {
            int part = c.ToolRacks[k];
            if (part >= c.PartCount || !c.DefOf(part).IsToolRack || c.Parts[part].Broken || ToolRender.ModelFor(c.DefOf(part).RackTool) is not { } model)
                continue;
            ref var p = ref c.Parts[part];
            var frame = Matrix4x4.CreateFromQuaternion(Rot24.Quat(p.Rot)) * Matrix4x4.CreateTranslation(p.Pos) * SegFrames[p.Seg <= c.JointCount && p.Seg <= Construct.MaxJoints ? p.Seg : 0];
            if (Vector3.DistanceSquared(eye, Vector3.Transform(Vector3.Zero, frame)) > ToolRackDrawNear * ToolRackDrawNear)
                continue;
            var o = ToolRacks.Out(p);
            var hooks = p.D.RackHooks;
            for (var h = 0; h < hooks.Length; h++)
            {
                if ((o & 1 << h) != 0)
                    continue;
                var m = HangDown * Matrix4x4.CreateTranslation(hooks[h]) * frame;
                for (var b = 0; b < model.Boxes.Length; b++)
                {
                    ref readonly var box = ref model.Boxes[b];
                    gfx.Draw(Matrix4x4.CreateScale(box.Size) * Matrix4x4.CreateTranslation(box.Center) * m, box.Color);
                }
            }
        }
    }

    /// <summary>A tool hung on a rack: its forward (-z, the bit) turned straight down.</summary>
    private static readonly Matrix4x4 HangDown = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    public const float ToolRackDrawNear = 40f;

    private static void DrawRacks(Renderer gfx, ConstructWorld world, Construct c)
    {
        var eye = gfx.CameraPosition;
        for (var k = 0; k < c.PieceRackCount; k++)
        {
            int part = c.PieceRacks[k];
            if (part >= c.PartCount || world.StoreOf(c, part) is not { ItemCount: > 0 } st)
                continue;
            var rd = ConstructPads.RackDef(c, part); // (a pad's owner tile draws the whole pad's pieces)
            ConstructRackPack.Ensure(rd, st);
            ref var p = ref c.Parts[part];
            var segFrame = SegFrames[p.Seg <= c.JointCount && p.Seg <= Construct.MaxJoints ? p.Seg : 0];
            var rackRot = Rot24.Quat(p.Rot);
            var frame = Matrix4x4.CreateFromQuaternion(rackRot) * Matrix4x4.CreateTranslation(p.Pos) * segFrame;
            StoreLabels.Rack(gfx, rd, st, frame); // (its label: what it holds, StoreLabels.cs)
            var sliding = rd.IsLayDownPad && PadLanding.Arrivals(c, part, st, ConstructConveyor.Clock); // (a piece just rolled off its run slides into its place: PadLanding.cs)
            var centre = Vector3.Transform((rd.BoundsMin + rd.BoundsMax) * 0.5f, frame);
            var spread = (rd.BoundsMax - rd.BoundsMin).Length() * 0.5f;
            var away = Vector3.Distance(eye, centre) - spread; // (metres to the rack's nearest side, about)
            var near = away < ConstructConveyor.RackDrawMid;
            var smallest = away < ConstructConveyor.RackDrawNear ? 0f : away * ConstructConveyor.RackDetailPerMetre; // (past the near range, boxes this small are left out)
            var hide = rd.GantryTable && world.GantryJobCount > 0 ? ConstructGantry.CarriedOff(world, c.Id, part, ConstructConveyor.Clock) : -1; // (a module a gantry's arm carries: its copy here isn't drawn)
            Span<byte> held = stackalloc byte[ConstructRackPack.MaxLanes];
            Span<byte> ranks = stackalloc byte[ConstructStation.MaxArms];
            int tidySlab = -1, tidyLane = -1; // (a piece a station's rover carries on its storage pad: ConstructStationTidy.cs)
            if (rd.IsLayDownPad)
                ConstructStation.TidyHeld(c, part, st, rd, ConstructConveyor.Clock, out tidySlab, out tidyLane);
            for (var s = 0; s < st.SlabN; s++)
            {
                if (ConstructParts.Get(st.Slabs![s].Def) is not { } d || d.Boxes.Length == 0)
                    continue;
                // (pieces a station's rover holds off this pick pad on their way to the build: the pad's copies of them aren't drawn,
                // the top ones of the stacks its takes come off, ConstructStationPads.HeldOff)
                var anyHeld = false;
                if (rd.IsLayDownPad && ConstructStation.HeldOff(c, part, st.Slabs[s].Def, ConstructConveyor.Clock, ranks) is var off and > 0)
                {
                    held.Clear();
                    for (var i = 0; i < off; i++)
                        if (ConstructRackPack.NthLast(st, st.Slabs[s].Def, ranks[i], out var hs, out var hl, out var hy) && hs == s)
                            (held[hl], anyHeld) = ((byte)Math.Max(held[hl], st.SlabLanes![s * ConstructRackPack.MaxLanes + hl] - hy), true);
                }
                if (s == tidySlab && tidyLane >= 0)
                {
                    if (!anyHeld)
                        held.Clear();
                    (held[tidyLane], anyHeld) = ((byte)Math.Max(held[tidyLane], (byte)1), true);
                }
                var skipLane = -1;
                if (hide >= 0 && st.Slabs[s].Def == hide)
                {
                    for (var l = st.Slabs[s].Lanes - 1; l >= 0 && skipLane < 0; l--)
                        if (st.SlabLanes![s * ConstructRackPack.MaxLanes + l] > 0)
                            skipLane = l; // (the top piece of the last lane: the one the fit takes, ConstructRackPack.LastOf)
                    hide = -1;
                }
                if (!near && !anyHeld && !sliding)
                {
                    ConstructRackPack.SlabBox(rd, st, s, d, out var mn, out var mx);
                    gfx.Draw(Matrix4x4.CreateScale(mx - mn) * Matrix4x4.CreateTranslation((mn + mx) * 0.5f) * frame, d.Boxes[0].Color);
                    continue;
                }
                for (var l = 0; l < st.Slabs[s].Lanes; l++)
                {
                    int n = st.SlabLanes![s * ConstructRackPack.MaxLanes + l];
                    if (l == skipLane)
                        n--;
                    if (anyHeld)
                        n -= held[l];
                    for (var y = 0; y < n; y++)
                    {
                        var o = ConstructRackPack.Origin(rd, st.Slabs[s], d, l, y);
                        var turn = ConstructRackPack.Turn(rd, d); // (a piece lying a quarter turned on a pad too narrow for it as it is, 2026-11-27)
                        var m = sliding && PadLanding.Moving(c, part, st.Slabs[s], l, y, p.Pos + Vector3.Transform(o, rackRot), rackRot * turn, ConstructConveyor.Clock, out var slide)
                            ? slide * segFrame : Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(o) * frame;
                        for (var bx = 0; bx < d.Boxes.Length; bx++)
                        {
                            ref readonly var box = ref d.Boxes[bx];
                            if (!box.Hidden && (smallest <= 0 || BoxMeasure(in box) >= smallest))
                                gfx.Draw(box.Model(0, box.Center) * m, box.Color, shape: box.Shape);
                        }
                    }
                }
                if (rd.IsToastRack)
                    ToastDividers(gfx, rd, st, s, d, frame);
            }
        }
    }

    private static readonly Vector3 DividerSteel = new(0x39 / 255f, 0x42 / 255f, 0x4b / 255f), DividerCap = new(0x1c / 255f, 0x1d / 255f, 0x1f / 255f),
        DividerBand = new(0xf2 / 255f, 0xb0 / 255f, 0x1e / 255f); // (MachineLook.Accent)

    /// <summary>
    /// A toast rack's divider posts (storage review, brief C look check): where a column of stood pieces crosses a seam between the rack's
    /// tiles, a 1 m post between its slots, at the column's two sides and every third gap between, so the pieces in the middle of a long
    /// rack read as held. Drawn only near and only beside stored pieces (a 16 x 16 rack draws none where it is empty): a slot's gap is 5 cm
    /// (ConstructRackPack.SlotSide), the post 3 cm, so a long piece runs past it.
    /// </summary>
    private static void ToastDividers(Renderer gfx, ConstructPartDef rd, CStore st, int s, ConstructPartDef d, Matrix4x4 frame)
    {
        ref readonly var sl = ref st.Slabs![s];
        if (sl.Lanes == 0 || rd.BlockCell <= 0)
            return;
        ConstructRackPack.Hold(rd, out var lo, out var hi);
        ConstructRackPack.StackBox(rd, sl, d, 0, 1, out var mn0, out var mx0);
        ConstructRackPack.StackBox(rd, sl, d, sl.Lanes - 1, 1, out var mnN, out var mxN);
        // (the seams: a tile's edge, its middle a cell from the next; the hold's -z end is 0.17 m inside the first tile's edge)
        var len = hi.Z - lo.Z;
        var edge = (rd.BlockCell - (len - rd.BlockCell * MathF.Floor(len / rd.BlockCell + 1e-4f))) * 0.5f; // (one tile's hold is shorter than its cell)
        for (var z = lo.Z - edge + rd.BlockCell; z < hi.Z - 0.05f; z += rd.BlockCell)
        {
            if (z <= mn0.Z + 0.05f || z >= mx0.Z - 0.05f)
                continue;
            for (var g = 0; g <= sl.Lanes; g++)
            {
                if (g != 0 && g != sl.Lanes && g % 3 != 0)
                    continue;
                float x;
                if (g == 0)
                    x = MathF.Min(mn0.X, mnN.X) - ConstructRackPack.GapX * 0.5f;
                else if (g == sl.Lanes)
                    x = MathF.Max(mx0.X, mxN.X) + ConstructRackPack.GapX * 0.5f;
                else
                {
                    ConstructRackPack.StackBox(rd, sl, d, g - 1, 1, out var a, out var b);
                    ConstructRackPack.StackBox(rd, sl, d, g, 1, out var a2, out var b2);
                    x = (MathF.Min(b.X, b2.X) + MathF.Max(a.X, a2.X)) * 0.5f; // (the middle of the gap, whichever way the rack is mirrored)
                }
                if (x < lo.X - 0.02f || x > hi.X + 0.02f)
                    continue;
                gfx.Draw(Matrix4x4.CreateScale(0.03f, 1f, 0.08f) * Matrix4x4.CreateTranslation(x, lo.Y + 0.5f, z) * frame, DividerSteel);
                gfx.Draw(Matrix4x4.CreateScale(0.036f, 0.08f, 0.086f) * Matrix4x4.CreateTranslation(x, lo.Y + 0.85f, z) * frame, DividerBand); // (a yellow band, as the end rails)
                gfx.Draw(Matrix4x4.CreateScale(0.04f, 0.05f, 0.09f) * Matrix4x4.CreateTranslation(x, lo.Y + 1.022f, z) * frame, DividerCap);
            }
        }
    }

    /// <summary>A box's size as seen: the square root of its two biggest sides (a long rod counts by its length as well as its width), as the merged far detail measures one.</summary>
    private static float BoxMeasure(in CPartBox box)
    {
        var a = MathF.Abs(box.Half.X);
        var b = MathF.Abs(box.Half.Y);
        var c = MathF.Abs(box.Half.Z);
        var big = MathF.Max(a, MathF.Max(b, c));
        var mid = MathF.Max(MathF.Min(a, b), MathF.Min(MathF.Max(a, b), c));
        var m = 2 * MathF.Sqrt(big * mid);
        return box.Glow ? m * 4 : m; // (a glowing box reads from further, as a lamp does)
    }

    /// <summary>
    /// A chute's flexible section: a ribbed bellows on a curve from <paramref name="a"/> to <paramref name="b"/>, leaving each
    /// end the way it leaves it at rest, going from the duct's colour to red as it nears its limit (ConstructFlexChute.cs).
    /// </summary>
    private static void Bellows(Renderer gfx, Construct c, int flex, Vector3 a, Vector3 b, float radius, uint paint)
    {
        ref var f = ref c.FlexSections![flex];
        var strain = ConstructRoutes.FlexStrain(c, flex, out _, out _);
        ConstructRoutes.FlexEnds(c, flex, out var fromA, out var fromB);
        ConstructRoutes.Point(c, f.Route, f.Seg - 1, out var sa);
        ConstructRoutes.Point(c, f.Route, f.Seg, out var sb);
        var len = Vector3.Distance(a, b);
        var ta = Vector3.Normalize(Vector3.TransformNormal(fromA, SegFrames[sa])) * (len / 3);
        var tb = Vector3.Normalize(Vector3.TransformNormal(fromB, SegFrames[sb])) * (len / 3);
        var (c1, c2) = (a + ta, b - tb);
        var ribs = Math.Clamp((int)(len / 0.1f), 4, 14);
        var colour = paint != 0 ? ConstructPaint.ToVector(paint) : Colour(RouteType.Chute);
        colour = Vector3.Lerp(colour, new Vector3(0.85f, 0.14f, 0.1f), Math.Clamp((strain - 0.7f) / 0.3f, 0, 1));
        var prev = a;
        for (var s = 1; s <= ribs; s++)
        {
            var t = s / (float)ribs;
            var u = 1 - t;
            var p = u * u * u * a + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * b;
            var d = p - prev;
            var l = d.Length();
            if (l > 1e-4f)
            {
                var basis = Basis(d / l);
                gfx.Draw(Matrix4x4.CreateScale(radius * 1.7f, radius * 1.7f, l) * basis * Matrix4x4.CreateTranslation((prev + p) * 0.5f), colour * 0.8f);
                gfx.Draw(Matrix4x4.CreateScale(radius * 2.15f, radius * 2.15f, MathF.Min(0.035f, l * 0.5f)) * basis * Matrix4x4.CreateTranslation(prev + d * 0.5f), colour);
            }
            prev = p;
        }
        LastBellows++;
    }

    /// <summary>The remover tool's marked links, red and through the parts (unlit; allocation-free).</summary>
    public static void DrawSelected(Renderer gfx, RemoverSelection sel, float alpha, bool blendTicks)
    {
        gfx.SetDepthTest(false);
        for (var i = 0; i < sel.Count; i++)
        {
            var it = sel[i];
            var c = it.Ref;
            if (!it.Route || it.Index >= c.RouteCount)
                continue;
            ref var r = ref c.Routes[it.Index];
            if ((ushort)(((int)r.Type << 8) | r.To) != it.Def)
                continue;
            Frames(c, alpha, blendTicks);
            var a = At(c, it.Index, -1);
            for (var s = 0; s <= r.Count; s++)
            {
                var b = At(c, it.Index, s);
                Line(gfx, a, b, new Vector3(1f, 0.22f, 0.18f), 0.85f, ConstructRoutes.Radius(r.Type) * 1.1f);
                a = b;
            }
        }
        gfx.SetDepthTest(true);
    }

    /// <summary>The preview of the link being routed, highlight-all and the aimed link: unlit, through the parts (only with the linking tool).</summary>
    private const float BuriedShow = 6f; // the linking tool shows links in the walls this near the eye (highlight all shows them all)

    public static void DrawOverlay(Renderer gfx, ConstructWorld world, float alpha, bool blendTicks)
    {
        if (!ConstructRender.ShowWires)
            return;
        gfx.SetDepthTest(false);
        // Links in the walls (ConstructRoutesWalls.cs): with the tool out, a thin line through the wall where each runs.
        var eye = gfx.CameraPosition;
        if (!Highlight)
            foreach (var c in world.Bodies)
            {
                if (c.RouteCount == 0)
                    continue;
                var far = c.Radius + BuriedShow + 2f; // (a body whose every part is out of reach: none of its links is walked; 2 m for the tick's blend)
                if (Vector3.DistanceSquared(c.WorldCom, eye) > far * far)
                    continue;
                var framed = false;
                for (var k = 0; k < c.RouteCount; k++)
                {
                    ref var r = ref c.Routes[k];
                    if (!ConstructRoutes.Buryable(r.Type) || AimBody == c && k == AimRoute)
                        continue;
                    for (var i = 0; i <= r.Count; i++)
                    {
                        if (!ConstructRoutes.SegmentBuried(c, k, i))
                            continue;
                        if (!framed)
                        {
                            Frames(c, alpha, blendTicks);
                            framed = true;
                        }
                        var a = At(c, k, i - 1);
                        var b = At(c, k, i);
                        Geometry.ClosestSegmentSegment(a, b, eye, eye, out var near, out _);
                        if (Vector3.DistanceSquared(near, eye) > BuriedShow * BuriedShow)
                            continue; // (only the walls round the player: a whole ship's wiring at once is a tangle)
                        Line(gfx, a, b, ConstructRoutes.SegmentHealth(c, k, i) <= 0 ? new Vector3(1f, 0.25f, 0.2f) : Colour(r.Type) * 1.6f + new Vector3(0.08f), 0.45f, ConstructRoutes.Radius(r.Type) * 0.6f);
                    }
                }
            }
        foreach (var c in world.Bodies)
        {
            if (c.RouteCount == 0 || !Highlight && AimBody != c)
                continue;
            Frames(c, alpha, blendTicks);
            for (var k = 0; k < c.RouteCount; k++)
            {
                if (!Highlight && k != AimRoute)
                    continue;
                ref var r = ref c.Routes[k];
                var colour = k == AimRoute && AimBody == c ? new Vector3(1f, 1f, 0.4f) : Colour(r.Type) * 1.4f;
                var a = At(c, k, -1);
                for (var i = 0; i <= r.Count; i++)
                {
                    var b = At(c, k, i);
                    Line(gfx, a, b, ConstructRoutes.SegmentHealth(c, k, i) <= 0 ? new Vector3(1f, 0.25f, 0.2f) : colour, 0.8f, ConstructRoutes.Radius(r.Type) * 0.8f);
                    a = b;
                }
            }
        }
        if (PreviewBody is { } pc && PreviewCount >= 2 && world.Get(pc.Id) == pc)
        {
            Frames(pc, alpha, blendTicks);
            var colour = PreviewBusy ? new Vector3(0.6f, 0.75f, 1f) : PreviewOk ? new Vector3(0.35f, 1f, 0.45f) : new Vector3(1f, 0.3f, 0.25f);
            var radius = ConstructRoutes.Radius(PreviewType);
            for (var i = 1; i < PreviewCount; i++)
            {
                var state = i == PreviewCount - 1 || PreviewFrom > 0 && i >= PreviewFrom;
                if (!state && i + PreviewTail < PreviewCount)
                    continue; // (a long link's far nodes: they were laid long ago, and this draws a piece at a time)
                if (float.IsNaN(PreviewPts[i - 1].X) || float.IsNaN(PreviewPts[i].X))
                    continue; // (the gap between two links of a bundle)
                var a = Vector3.Transform(PreviewPts[i - 1], SegFrames[Math.Min(PreviewSeg[i - 1], (byte)Construct.MaxJoints)]);
                var b = Vector3.Transform(PreviewPts[i], SegFrames[Math.Min(PreviewSeg[i], (byte)Construct.MaxJoints)]);
                if (PreviewType == RouteType.Conveyor && PreviewWidth > 0f && Vector3.DistanceSquared(a, b) > 1e-8f)
                {
                    // (a conveyor's ghost is its bed at the width it will be laid, with a square corner at each node)
                    var len = Vector3.Distance(a, b);
                    var basis = Basis((b - a) / len);
                    var tint = state ? colour : new Vector3(0.9f, 0.9f, 0.4f);
                    gfx.Draw(Matrix4x4.CreateScale(PreviewWidth, 0.03f, len) * basis * Matrix4x4.CreateTranslation((a + b) * 0.5f), tint, 0.5f, mode: 2);
                    if (i < PreviewCount - 1)
                        gfx.Draw(Matrix4x4.CreateScale(PreviewWidth, 0.035f, PreviewWidth) * basis * Matrix4x4.CreateTranslation(b), tint, 0.5f, mode: 2);
                    continue;
                }
                Line(gfx, a, b, state ? colour : new Vector3(0.9f, 0.9f, 0.4f), 0.75f, radius);
                gfx.Draw(Matrix4x4.CreateScale(radius * 2.4f) * Matrix4x4.CreateTranslation(b), state ? colour : new Vector3(1f, 0.85f, 0.3f), 0.85f, mode: 2);
            }
        }
        gfx.SetDepthTest(true);
    }

    /// <summary>Each segment's rest frame to world matrix this frame (blended between ticks).</summary>
    private static void Frames(Construct c, float alpha, bool blendTicks)
    {
        var pos = blendTicks ? Vector3.Lerp(c.PrevPos, c.Pos, alpha) : c.Pos;
        var rot = blendTicks ? Quaternion.Slerp(c.PrevRot, c.Rot, alpha) : c.Rot;
        var body = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos);
        SegFrames[0] = body;
        for (var s = 1; s <= c.JointCount && s <= Construct.MaxJoints; s++)
        {
            ConstructRender.SegPoseBlended(c, s, blendTicks ? alpha : 1f, out var q, out var t);
            SegFrames[s] = Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t) * body;
        }
    }

    private static Vector3 At(Construct c, int route, int i)
    {
        var p = ConstructRoutes.LivePoint(c, route, i, out var seg);
        return Vector3.Transform(p, SegFrames[seg >= 0 && seg <= c.JointCount && seg <= Construct.MaxJoints ? seg : 0]);
    }

    public static Vector3 Colour(RouteType t) => t switch
    {
        RouteType.Data => new Vector3(0.18f, 0.42f, 0.26f),
        RouteType.Power => new Vector3(0.12f, 0.12f, 0.13f),
        RouteType.Pipe => new Vector3(0.62f, 0.64f, 0.68f), // one neutral pipe for every fluid (decision 28)
        RouteType.Shaft => new Vector3(0.5f, 0.52f, 0.55f),
        RouteType.Feed => new Vector3(0.42f, 0.38f, 0.14f),
        RouteType.Conveyor => ConvRail,
        _ => new Vector3(0.45f, 0.47f, 0.42f),
    };

    internal static Matrix4x4 Basis(Vector3 z, float roll = 0)
    {
        var x = MathF.Abs(z.Y) < 0.95f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z)) : Vector3.UnitX;
        var y = Vector3.Cross(z, x);
        if (roll != 0)
        {
            var cr = MathF.Cos(roll);
            var sr = MathF.Sin(roll);
            (x, y) = (x * cr + y * sr, y * cr - x * sr);
        }
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
    }

    /// <summary>One segment piece of a type from <paramref name="a"/> to <paramref name="b"/>.</summary>
    internal static void Piece(Renderer gfx, RouteType type, Vector3 a, Vector3 b, Vector3 z, float radius, bool dim, uint paint = 0)
    {
        var len = Vector3.Distance(a, b);
        if (len < 1e-4f)
            return;
        var mid = (a + b) * 0.5f;
        var colour = (paint != 0 ? ConstructPaint.ToVector(paint) : Colour(type)) * (dim ? 0.55f : 1f);
        var basis = Basis(z);
        var at = Matrix4x4.CreateTranslation(mid);
        switch (type)
        {
            case RouteType.Data:
                gfx.Draw(Matrix4x4.CreateScale(radius * 2f, radius * 1.25f, len) * basis * at, colour);
                break;
            case RouteType.Power:
                gfx.Draw(Matrix4x4.CreateScale(radius * 2f, radius * 1.3f, len) * basis * at, colour);
                gfx.Draw(Matrix4x4.CreateScale(radius * 0.5f, radius * 1.34f, len * 0.999f) * basis * at, new Vector3(0.75f, 0.12f, 0.1f) * (dim ? 0.55f : 1f)); // (the red stripe)
                break;
            case RouteType.Shaft:
            case RouteType.Pipe:
            {
                // Round: two square boxes turned 45 degrees about the axis make an octagon.
                var d = radius * 1.84f;
                gfx.Draw(Matrix4x4.CreateScale(d, d, len) * basis * at, colour);
                gfx.Draw(Matrix4x4.CreateScale(d, d, len * 0.998f) * Basis(z, MathF.PI / 4) * at, colour);
                if (type == RouteType.Shaft)
                    break;
                // A flange ring at each end, so a pipe reads as round sections joined at its nodes.
                var ring = colour * 0.75f;
                var fd = d * 1.3f;
                var thick = MathF.Min(0.05f, len * 0.4f);
                gfx.Draw(Matrix4x4.CreateScale(fd, fd, thick) * basis * Matrix4x4.CreateTranslation(a + z * (thick * 0.5f)), ring);
                gfx.Draw(Matrix4x4.CreateScale(fd, fd, thick) * basis * Matrix4x4.CreateTranslation(b - z * (thick * 0.5f)), ring);
                break;
            }
            case RouteType.Feed:
                // A flat belt in a yellow-striped chute: it has to read as something not to shoot.
                gfx.Draw(Matrix4x4.CreateScale(radius * 2.4f, radius * 1.3f, len) * basis * at, colour);
                gfx.Draw(Matrix4x4.CreateScale(radius * 0.6f, radius * 1.34f, len * 0.999f) * basis * at, new Vector3(0.85f, 0.65f, 0.1f) * (dim ? 0.55f : 1f));
                break;
            default: // the chute: a square duct with a rim at each end
                gfx.Draw(Matrix4x4.CreateScale(radius * 2f, radius * 2f, len) * basis * at, colour);
                gfx.Draw(Matrix4x4.CreateScale(radius * 2.2f, radius * 2.2f, 0.04f) * basis * Matrix4x4.CreateTranslation(a + z * 0.02f), colour * 0.7f);
                gfx.Draw(Matrix4x4.CreateScale(radius * 2.2f, radius * 2.2f, 0.04f) * basis * Matrix4x4.CreateTranslation(b - z * 0.02f), colour * 0.7f);
                break;
        }
    }

    /// <summary>A half shaft's ends: the sleeve its rod plunges into as the hub moves, and the CV boot at the hub.</summary>
    private static void Plunge(Renderer gfx, Vector3 a, Vector3 b, Vector3 z, float len, float radius)
    {
        var steel = new Vector3(0.32f, 0.33f, 0.35f);
        var sleeve = MathF.Min(0.45f * len, 0.4f);
        var d = radius * 2.5f;
        gfx.Draw(Matrix4x4.CreateScale(d, d, sleeve) * Basis(z) * Matrix4x4.CreateTranslation(a + z * (sleeve * 0.5f)), steel);
        var boot = MathF.Min(0.25f * len, radius * 3f);
        gfx.Draw(Matrix4x4.CreateScale(d * 1.1f, d * 1.1f, boot) * Basis(z) * Matrix4x4.CreateTranslation(b - z * (boot * 0.5f)), new Vector3(0.12f, 0.12f, 0.13f));
    }

    /// <summary>The elbow piece at a bend: a joint block (a shaft's U joint: a cross between two yokes).</summary>
    internal static void Elbow(Renderer gfx, RouteType type, Vector3 at, Vector3 from, Vector3 to, float radius, uint paint = 0)
    {
        var colour = paint != 0 ? ConstructPaint.ToVector(paint) : Colour(type);
        if (type == RouteType.Shaft)
        {
            var steel = new Vector3(0.32f, 0.33f, 0.35f);
            gfx.Draw(Matrix4x4.CreateScale(radius * 3.2f, radius * 0.9f, radius * 0.9f) * Basis(from) * Matrix4x4.CreateTranslation(at), steel);
            gfx.Draw(Matrix4x4.CreateScale(radius * 0.9f, radius * 3.2f, radius * 0.9f) * Basis(to) * Matrix4x4.CreateTranslation(at), steel);
            gfx.Draw(Matrix4x4.CreateScale(radius * 2.4f, radius * 2.4f, radius * 1.2f) * Basis(from) * Matrix4x4.CreateTranslation(at - from * radius * 1.2f), colour * 0.8f);
            gfx.Draw(Matrix4x4.CreateScale(radius * 2.4f, radius * 2.4f, radius * 1.2f) * Basis(to) * Matrix4x4.CreateTranslation(at + to * radius * 1.2f), colour * 0.8f);
            return;
        }
        var mid = Vector3.Normalize(from + to);
        var size = type == RouteType.Chute ? radius * 2.1f : radius * 2.05f;
        gfx.Draw(Matrix4x4.CreateScale(size) * Basis(mid.LengthSquared() > 1e-6f ? mid : from) * Matrix4x4.CreateTranslation(at), colour * 0.9f);
    }

    internal static void Line(Renderer gfx, Vector3 a, Vector3 b, Vector3 colour, float opacity, float radius)
    {
        var d = b - a;
        var len = d.Length();
        if (len < 1e-3f)
            return;
        gfx.Draw(Matrix4x4.CreateScale(MathF.Max(0.03f, radius * 2f), MathF.Max(0.03f, radius * 2f), len) * Basis(d / len) * Matrix4x4.CreateTranslation((a + b) * 0.5f), colour, opacity, mode: 2);
    }
}
