using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Body styles phase 7b (docs/vehiclekit/BODY-STYLES.md, section 14): lamps on constructs light what is round them through the game's light system, as the
/// muzzle flash does (<see cref="LightGrid.AddDynamic"/>, the shader's <c>ApplyLightAt</c>): a lined bay's lamps (<see cref="ConstructPartDef.Lamps"/>) and a
/// Lamp logic part that is on. The nearest to the eye within <see cref="Reach"/> take whatever dynamic lights the frame has left (at most
/// <see cref="LampsLit"/>), each faded as it nears the next one left out and the reach, so lights hand over without popping. Nothing
/// allocates in a steady frame: a body's lamp parts are gathered once a rebuild.
/// </summary>
public static class ConstructLamps
{
    /// <summary>
    /// How far from the eye a lamp is lit, and how far its light reaches. The strengths (this and <see cref="DarkStrength"/>, which a
    /// ship design's baked room light takes too, FrameStrength) were a quarter lower on 2026-11-29 (Karl): white wall paint a metre or
    /// two from a ceiling strip came out 95-100% white, live or baked.
    /// </summary>
    public const float Reach = 16f, Range = 4.5f, Strength = 1.05f;

    /// <summary>
    /// How far from the eye a ship design's room lamp is lit (m), with Baked ship lighting off. Karl, 2026-11-29: a corridor seen down a
    /// chain of open doorways was grey from the far end and lit up as he walked nearer, as its lamps came into <see cref="Reach"/>. A room's
    /// lamps are long strips (up to <see cref="DesignParts.BarRun"/>), few to a room, so they all count out to here, the hidden ones
    /// <see cref="HiddenPenalty"/> farther: the rooms the eye sees take the dynamic lights first.
    /// </summary>
    public const float DesignReach = 48f;

    /// <summary>
    /// How much farther a ship design's hidden room lamp counts (m), in place of <see cref="HiddenPenalty"/>: a design's rooms are many and
    /// stacked, so the 12 strips of the bridge on the deck above (4.5 m off, hidden) outranked the corridor's seen strips 10 to 20 m down
    /// the doorways, and Engineering's 30 m off through the far door (Karl, 2026-11-29). A room strip lights its own room alone (its
    /// shadow keeps it in), so a hidden one adds little: every room the eye sees comes first, the hidden take what is left.
    /// </summary>
    public const float DesignHiddenPenalty = DesignReach; // (the strengths go through the shader's soft knee on an unlit map: Lighting.cs ApplyLightAt)

    /// <summary>
    /// In the dark (a storm's dusk: <see cref="ColdStorm.Dusk"/>) lamps are lit from further off and throw their light further
    /// and harder: pools of light on the ground. The same lights as by day (<see cref="LampsLit"/>), so a
    /// pixel costs what it did; only their numbers change.
    /// </summary>
    public const float DarkReach = 60f, DarkRange = 15f, DarkStrength = 1.95f;

    /// <summary>
    /// The longest a part's "light" may reach (m; <see cref="ConstructPartDef.LightRange"/>): a Floodlight L's throw (160 m in the designer,
    /// more on a bigger one: a landing light that reaches the ground from a hover), and what a lamp shadow slot then holds. 32 m before
    /// 2026-11-29, which cut every ship floodlight's beam short of the ground.
    /// </summary>
    public const float MaxRange = 200f;

    /// <summary>
    /// How much of a spot's half angle its shadow and fill reach past its cone, as a cosine (Lighting.Glsl's <c>DynLight</c>: the fill's
    /// wider cone starts 0.35 under the cone's own cosine).
    /// </summary>
    public const float FillCos = 0.35f;

    /// <summary>A plain lamp's light in the dark: the orange of an old sodium lamp, against the dusk's blue.</summary>
    public static readonly Vector3 DarkColour = new(1f, 0.74f, 0.36f);

    /// <summary>How dark the scene is, 0 (day, or under a roof, where a lamp a metre from a wall would burn it white: the plain reach and range) to 1 (set each frame by Program.Storm.cs: a storm's dusk, or night on a planetoid's dark side, out under the open sky).</summary>
    public static float Dark;

    /// <summary>
    /// The most lamps lit a frame (2026-11-29: 32 before the lights went into the GPU's clusters, LightGrid.cs). The first
    /// <see cref="LightGrid.MaxShadowed"/> are shadowed as every lit lamp was; past them a lamp is lit only while the eye sees it, since
    /// its light goes through walls (it fades out as it is hidden).
    /// </summary>
    public const int LampsLit = 128;

    // (twice the lamps lit as candidates, the nearest: they are then put in order by whether the eye sees them, Seen; a design's deck
    // holds 100 lamps, and too few let the hidden ones a deck up crowd out a room seen 30 m down the doorways: Karl, 2026-11-29)
    private const int Keep = LampsLit * 2 + 1;

    // (the lamps in reach a frame, gathered in any order and the nearest Keep picked by a sort: a sorted insert cost each lamp the
    // shift of every farther one; more than this in reach and the rest are left out, counted in LastNear)
    private const int Most = 2048;
    private static readonly float[] SortD = new float[Most];
    private static readonly int[] Sel = new int[Most];

    /// <summary>
    /// How much farther a lamp counts when a wall, a floor or a deck stands between it and the eye (m). Karl, 2026-11-21: a Zero
    /// Day room went dark at one end or the other by where you stood, its deck and the one under it holding 30 to 60 lamps in reach
    /// and only the nearest lit; the lamps of the room you are in now come first, and a lamp behind a wall still beats a far one in
    /// the room (its light may come round a door).
    /// </summary>
    public const float HiddenPenalty = 8f;

    private static readonly float[] BestD = new float[Most], BestKey = new float[Most], BestReach = new float[Most], BestHide = new float[Most];
    private static readonly int[] Order = new int[Most];
    private static readonly Vector3[] BestPos = new Vector3[Most], BestCol = new Vector3[Most];
    // (who each kept lamp is, for its shadow: LampShadows.cs; sub -1: on a moving segment, unshadowed)
    private static readonly Construct?[] BestBody = new Construct?[Most];
    private static readonly int[] BestPart = new int[Most], BestSub = new int[Most];
    private static readonly Vector3[] BestLocal = new Vector3[Most], BestBodyPos = new Vector3[Most];
    private static readonly Quaternion[] BestRot = new Quaternion[Most];
    // (each kept lamp's own light: its range, its strength over the plain one, its spot's world direction and cosine, -2 all round,
    // and its direction in the body's frame for its shadow's faces)
    private static readonly float[] BestRange = new float[Most], BestStrength = new float[Most], BestCos = new float[Most];
    private static readonly Vector3[] BestDir = new Vector3[Most], BestBodyDir = new Vector3[Most];
    // (how far down a long spot's axis the eye's nearest point is (m): Seen looks there, at what it lights, not at its bulb)
    private static readonly float[] BestSeeT = new float[Most];
    // (a strip's half length along it and its face, in the world: zero for a point lamp)
    private static readonly Vector3[] BestHalf = new Vector3[Most], BestFace = new Vector3[Most];

    // (a kept lamp baked into its ship's light grid: it lights the design mesh from there alone, so the frame's live copy is marked for
    // the design shader to leave out, and lights only people and loose parts: ShipLightBake.cs, Lighting.Glsl SHIP_SKIP)
    private static readonly bool[] BestBaked = new bool[Most];
    private static bool _offerBaked;

    /// <summary>This frame's lamp strength (by day <see cref="Strength"/>, more in the dark): what a baked ship grid's light is drawn at.</summary>
    public static float FrameStrength = Strength;

    /// <summary>Lamps lit this frame and lamps in reach (the F9 window and the smoke log).</summary>
    public static int LastLit, LastNear;

    /// <summary>Lamps in reach past the <c>Most</c> a frame can gather (the farthest of them left out), since start; logged when it grows.</summary>
    public static long Dropped;
    private static long _droppedLogged;

    /// <summary>
    /// The frame's lamps as they reach the eye (2026-11-29): the first-person gun is drawn in camera space and lit by one sample at
    /// the eye (LightGrid.BeginViewModel), which held no lamps, so aboard a lamp-lit ship (a dark interior to the sun) it drew black.
    /// <see cref="EyeLight"/> is the light arriving there, each lamp as the eye sees it (Seen); <see cref="EyeDir"/> its weighted way.
    /// </summary>
    public static Vector3 EyeLight, EyeDir;

    public static void AddLights(ConstructWorld world, Vector3 eye, float alpha, bool blendTicks)
    {
        var free = LightGrid.DynamicFree;
        LastLit = LastNear = 0;
        EyeLight = EyeDir = Vector3.Zero;
        LampBeams.Clear();
        if (free <= 0)
            return;
        var room = Math.Min(free, LampsLit);
        var keep = Math.Min(room * 2 + 1, Keep);
        var n = 0;
        var dark = Math.Clamp(Dark, 0f, 1f);
        float reach = Reach + (DarkReach - Reach) * dark, range = Range + (DarkRange - Range) * dark, strength = Strength + (DarkStrength - Strength) * dark;
        _range = range;
        FrameStrength = strength;
        foreach (var c in world.Bodies)
        {
            if (c.SpaceAway != 0)
                continue;
            if (c.LampStamp != c.StructStamp)
                Gather(c);
            if (c.LampParts.Length == 0)
                continue;
            var pos = blendTicks ? Vector3.Lerp(c.PrevPos, c.Pos, alpha) : c.Pos;
            var far = (c.HasDesign ? MathF.Max(reach, DesignReach) : reach) + c.Radius + MathF.Max(c.LampReachMore, 0f);
            if (Vector3.DistanceSquared(c.WorldCom, eye) > far * far)
                continue; // (every part is within Radius of the centre of mass: a 200 m works is lit at its far end too)
            var rot = blendTicks ? Quaternion.Slerp(c.PrevRot, c.Rot, alpha) : c.Rot;
            var baked = c.HasDesign && ConstructRender.ShipLightBaked(c);
            if (c.HasDesign)
                DesignLightSwitches.Step(c, ConstructRender.Now); // (its rooms' lights eased to their switches, once a frame)
            foreach (var i in c.LampParts)
            {
                ref var p = ref c.Parts[i];
                if (p.Broken)
                    continue;
                var d = c.DefOf(i);
                if (d.Logic == CLogic.Lamp)
                {
                    if ((d.Mains ? MainsLit(c, i) : p.Out >= 0.5f) && LampColour(c, i, d) is var lc && lc != Vector3.Zero)
                        Offer(c, i, 0, d.LightAt ?? (d.BoundsMin + d.BoundsMax) * 0.5f, d.LightCone > 0f ? lc : Vector3.Lerp(lc, DarkColour, dark), pos, rot, eye, reach, ref n, d); // (a floodlight keeps its own white: only plain lamps turn sodium)
                    continue;
                }
                var sub = 0;
                var lines = d.LampLines.Length == d.Lamps.Length ? d.LampLines : null; // (a design room's or light bar's lamps are strips)
                var tint = c.HasDesign && d.Lamps.Length > 0 ? DesignLightSwitches.Light(c, i) : Vector3.One; // (its room's switch: off, a fade, its colour and brightness)
                if (tint == Vector3.Zero)
                    continue;
                _offerBaked = baked && lines != null && DesignParts.IsDesign(d) && c.MoveSeg(p.Seg) == 0; // (as ShipLightBake.Take takes them)
                var lineReach = lines != null && DesignParts.IsDesign(d) ? MathF.Max(reach, DesignReach) : reach; // (a design's room strips: DesignReach)
                for (var l = 0; l < d.Lamps.Length; l++)
                {
                    var (at, colour) = d.Lamps[l];
                    colour *= tint;
                    if (lines != null)
                        Offer(c, i, sub++, at, colour, pos, rot, eye, lineReach, ref n, null, lines[l].Half, lines[l].Face);
                    else
                        Offer(c, i, sub++, at, colour, pos, rot, eye, reach, ref n);
                }
                _offerBaked = false;
                // (a ship's light strips go out with its power; a hull with no battery keeps them, as they glow; a lined bay's lamps already light its panels)
                if (d.Lamps.Length == 0 && (!c.HasBattery || c.PowerOn))
                    foreach (var s in StripLamps(d))
                        Offer(c, i, sub++, s.At, s.Colour, pos, rot, eye, reach, ref n, null, s.Half, s.Face);
            }
        }
        LastNear = n;
        if (Dropped > _droppedLogged && _frame % 600 == 0)
        {
            Console.WriteLine($"[lamps] more than {Most} lamps in reach: {Dropped - _droppedLogged} left out (the farthest) since the last line");
            _droppedLogged = Dropped;
        }
        var cand = Math.Min(n, keep);
        // The nearest keep of them (in order of distance: the rays below go to the nearest first).
        for (var k = 0; k < n; k++)
        {
            SortD[k] = BestD[k];
            Sel[k] = k;
        }
        Array.Sort(SortD, Sel, 0, n);
        _frame++;
        var rays = 0;
        // The candidates in order of distance, a lamp the eye can't see counting HiddenPenalty farther (an insertion sort: mostly in order already).
        for (var kk = 0; kk < cand; kk++)
            BestHide[Sel[kk]] = SeenCached(world, eye, Sel[kk], ref rays);
        // A ship design's room is lit by all its lamps once the eye sees any of them (Karl, 2026-11-29: a corridor seen down open doorways
        // stayed dark, its strips beside the doorway's line hidden by the jambs): a room's lamps are one part, so they share their least hidden.
        for (var kk = 0; kk < cand; kk++)
        {
            var k = Sel[kk];
            if (BestReach[k] >= DesignReach && BestHide[k] > 0f)
                for (var jj = 0; jj < cand; jj++)
                {
                    var j = Sel[jj];
                    if (BestHide[j] < BestHide[k] && BestPart[j] == BestPart[k] && BestReach[j] >= DesignReach && ReferenceEquals(BestBody[j], BestBody[k]))
                        BestHide[k] = BestHide[j];
                }
        }
        for (var kk = 0; kk < cand; kk++)
        {
            var k = Sel[kk];
            BestKey[k] = BestD[k] + BestHide[k] * (BestReach[k] >= DesignReach ? DesignHiddenPenalty : HiddenPenalty);
            var at = kk;
            while (at > 0 && BestKey[Order[at - 1]] > BestKey[k])
            {
                Order[at] = Order[at - 1];
                at--;
            }
            Order[at] = k;
        }
        var lit = Math.Min(cand, room);
        var lamps = 0;
        for (var j = 0; j < lit; j++)
        {
            var k = Order[j];
            var fade = Math.Clamp((BestReach[k] - BestD[k]) / 3f, 0f, 1f);
            if (cand > room)
                fade *= Math.Clamp((BestKey[Order[room]] - BestKey[k]) / 1.5f, 0f, 1f); // (the next one left out: a lamp handing over dims rather than pops)
            if (lamps >= LightGrid.MaxShadowed && BestSub[k] >= 0)
                fade *= Math.Clamp((0.75f - BestHide[k]) * 2f, 0f, 1f); // (past the shadowed ones, only what the eye sees: LampsLit)
            if (fade > 0.01f)
            {
                var light = LightGrid.MaxDynamic - LightGrid.DynamicFree;
                var own = BestRange[k] > 0f;
                var r = own ? BestRange[k] : range; // (a long lamp keeps its own throw by day and at dusk: it already lights its floor)
                var col = BestCol[k] * (strength * BestStrength[k] * fade);
                if (BestFace[k] != Vector3.Zero)
                    LightGrid.AddStrip(BestPos[k], col, r, BestFace[k], BestHalf[k], BestBaked[k]); // (a strip: its room side only, along its length)
                else if (BestCos[k] >= -1f)
                {
                    LightGrid.AddDynamic(BestPos[k], col, r, BestDir[k], BestCos[k]);
                    LampBeams.Add(BestPos[k], BestDir[k], BestCos[k], col, r); // (its cone seen in the air: LampBeams.cs)
                }
                else
                    LightGrid.AddDynamic(BestPos[k], col, r);
                if (BestSub[k] >= 0 && BestBody[k] is { } body)
                    LampShadows.Offer(light, body, BestPart[k], BestSub[k], BestLocal[k], BestBodyPos[k], BestRot[k], own ? r : 0f, BestBodyDir[k], BestCos[k] >= -1f ? BestCos[k] - FillCos : -2f); // (its walls keep its light in: LampShadows.cs)
                LastLit++;
                lamps++;
                AtEye(eye, BestPos[k], col, r, BestFace[k], BestHalf[k], BestDir[k], BestCos[k], 1f - Math.Clamp(BestHide[k], 0f, 1f));
            }
        }
        for (var k = 0; k < n; k++)
            BestBody[k] = null; // (no references kept past the frame)
    }

    /// <summary>Rays a frame for <see cref="Seen"/>, nearest lamps first, and how many frames an answer is kept.</summary>
    private const int RaysPerFrame = 16, SeenKeep = 12; // (16 from 2026-11-29: twice the candidates, LampsLit)

    /// <summary>
    /// How much of <see cref="HiddenPenalty"/> a lamp's hidden share moves a frame. Sean, 2026-11-23: the works shed's light flickered
    /// and rolled as he walked: the pendants' rays crossed trusses and crane rails and flipped between seen and hidden, each flip moved
    /// a lamp 8 m in the order at once, and the lamps lit swapped with no fade (and their shadow slots with them). Eased over about
    /// 10 frames the order changes as smoothly as the distances do, and the hand-over's fade has time to work.
    /// </summary>
    private const float HideEase = 0.1f;

    private struct SeenEntry
    {
        public int Body, Part, Sub, Frame, Eased;
        public bool Seen;
        public float Hide; // (0 seen, 1 hidden, eased towards Seen)
    }

    private const int SeenWays = 4;

    private static readonly SeenEntry[] SeenCache = new SeenEntry[1024]; // (open slots keyed by lamp; a clash takes the slot: the works has hundreds of lamps in reach)
    private static int _frame;

    /// <summary>
    /// <see cref="Seen"/> kept a few frames per lamp: a ship deck has 60 lamps in reach, and a ray each a frame cost 3 ms on the
    /// cloud box. A lamp not tested yet counts as seen (by distance alone, as before) until its ray comes round. Returns the lamp's
    /// hidden share, 0 to 1, eased (<see cref="HideEase"/>).
    /// </summary>
    private static float SeenCached(ConstructWorld world, Vector3 eye, int k, ref int rays)
    {
        if (BestSub[k] < 0 || BestBody[k] is not { } c)
            return 0f;
        // Up to SeenWays slots from the hash: this lamp's own, else an empty one, else the one used longest ago (two lamps in reach
        // that hash alike never take each other's slot every frame, which reset both to seen).
        var home = (int)((uint)(c.Id * 73856093 ^ BestPart[k] * 19349663 ^ BestSub[k] * 83492791) % (uint)SeenCache.Length);
        var slot = -1;
        for (var w = 0; w < SeenWays && slot < 0; w++)
        {
            ref var x = ref SeenCache[(home + w) % SeenCache.Length];
            if (x.Eased != 0 && x.Body == c.Id && x.Part == BestPart[k] && x.Sub == BestSub[k])
                slot = (home + w) % SeenCache.Length;
        }
        var fresh = slot < 0;
        if (fresh)
        {
            slot = home;
            for (var w = 1; w < SeenWays; w++)
            {
                var at = (home + w) % SeenCache.Length;
                if (SeenCache[at].Eased < SeenCache[slot].Eased)
                    slot = at;
            }
            SeenCache[slot] = new SeenEntry { Body = c.Id, Part = BestPart[k], Sub = BestSub[k], Seen = true, Eased = _frame }; // (Frame 0: not tested yet)
        }
        ref var e = ref SeenCache[slot];
        if ((e.Frame == 0 || _frame - e.Frame >= SeenKeep) && rays < RaysPerFrame)
        {
            rays += BestSeeT[k] > 0f ? 2 : 1;
            var first = e.Frame == 0;
            (e.Seen, e.Frame) = (Seen(world, eye, k), _frame);
            if (first)
                e.Hide = e.Seen ? 0f : 1f; // (its first answer stands: a lamp new to the candidates is at their far end)
        }
        var step = Math.Min(_frame - e.Eased, 30) * HideEase;
        e.Eased = _frame;
        e.Hide = e.Seen ? MathF.Max(e.Hide - step, 0f) : MathF.Min(e.Hide + step, 1f);
        return e.Hide;
    }

    /// <summary>
    /// Whether the eye sees candidate <paramref name="k"/>: a ray from the eye to the lamp through the construct world, which holds
    /// the bodies at their tick pose, so both ends are moved there from the pose the lamp's body is drawn at (a ship at speed is
    /// metres from its tick pose between ticks). A lamp on a moving segment, or within 0.6 m, counts as seen; glass doesn't hide one.
    /// </summary>
    private static bool Seen(ConstructWorld world, Vector3 eye, int k)
    {
        if (BestSub[k] < 0 || BestBody[k] is not { } c)
            return true;
        var inv = Quaternion.Conjugate(BestRot[k]);
        var from = c.Pos + Vector3.Transform(Vector3.Transform(eye - BestBodyPos[k], inv), c.Rot);
        var bulb = c.Pos + Vector3.Transform(BestLocal[k], c.Rot);
        if (BestSeeT[k] > 0f)
        {
            // A long spot: seen when the eye sees the point on its axis nearest the eye (what it lights round you, not its bulb up in the
            // roof steel) and its beam reaches that point (not a pendant on the far side of a deck).
            var axis = Vector3.Transform(BestBodyDir[k], c.Rot);
            var lit = bulb + axis * BestSeeT[k];
            if (BestSeeT[k] > 0.35f && world.Raycast(bulb + axis * 0.35f, axis, BestSeeT[k] - 0.35f, out var down) && !down.Glass)
                return false;
            return Clear(world, from, lit, 0f);
        }
        if (BestFace[k] != Vector3.Zero)
        {
            // A strip (a design room's ceiling strip, a light bar): seen when the eye sees what it lights, a point 0.8 m into its room under
            // its point nearest the eye, not its middle on the ceiling, which a doorway's head hides from a few metres down a corridor
            // (Karl, 2026-11-29: a corridor seen through open doors stayed dark). Moved from the drawn pose to the tick pose as the eye is.
            var hh = BestHalf[k].LengthSquared();
            var near = BestPos[k] + (hh > 1e-6f ? BestHalf[k] * Math.Clamp(Vector3.Dot(eye - BestPos[k], BestHalf[k]) / hh, -1f, 1f) : Vector3.Zero) + BestFace[k] * 0.8f;
            return Clear(world, from, c.Pos + Vector3.Transform(Vector3.Transform(near - BestBodyPos[k], inv), c.Rot), 0f);
        }
        return Clear(world, from, bulb, 0.35f); // (0.35 m short: the lamp's own fitting)
    }

    /// <summary>Nothing but glass between <paramref name="from"/> and <paramref name="to"/> (stopping <paramref name="shortOf"/> short); within 0.6 m counts as clear.</summary>
    private static bool Clear(ConstructWorld world, Vector3 from, Vector3 to, float shortOf)
    {
        var dir = to - from;
        var d = dir.Length();
        if (d < 0.6f)
            return true;
        return !world.Raycast(from, dir / d, d - shortOf, out var hit) || hit.Glass;
    }

    // One lamp's light at the eye, as Lighting.Glsl's DynLight gives it to a face turned to it (no shadow: weighted by how much
    // the eye sees the lamp instead), added to EyeLight and EyeDir.
    private static void AtEye(Vector3 eye, Vector3 pos, Vector3 col, float range, Vector3 face, Vector3 half, Vector3 dir, float cos, float seen)
    {
        if (seen <= 0f || range <= 0f)
            return;
        var c = pos;
        var run = 1f;
        var hh = half.LengthSquared();
        if (hh > 1e-6f)
        {
            var hl = MathF.Sqrt(hh);
            var ax = half / hl;
            var t = Vector3.Dot(eye - c, ax);
            var dp = MathF.Max((eye - c - ax * t).Length(), 0.1f);
            const float StripPiece = 0.9f;
            run = MathF.Max((MathF.Atan((hl - t) / dp) + MathF.Atan((hl + t) / dp)) / (2f * MathF.Atan(StripPiece / dp)), 1f);
            c += ax * Math.Clamp(t, -hl, hl);
        }
        var l = c - eye;
        var d = l.Length();
        var q = Math.Clamp(d / range, 0f, 1f);
        var f = (1f - q * q) * (1f - q * q);
        if (f <= 0f)
            return;
        var ld = l / MathF.Max(d, 1e-3f);
        float k;
        if (face != Vector3.Zero)
            k = f * run * 2f * (0.05f + 0.95f * MathF.Max(Vector3.Dot(-ld, face), 0f)); // (a strip: Lighting.Glsl's StripFill)
        else if (cos >= -1f)
        {
            var cd = Vector3.Dot(-ld, dir);
            float Smooth(float a, float b, float x) { var u = Math.Clamp((x - a) / (b - a), 0f, 1f); return u * u * (3f - 2f * u); }
            k = f * (Smooth(cos, cos + (1f - cos) * 0.35f, cd) + 0.14f * Smooth(cos - 0.35f, cos, cd)); // (a spot: its SpotFill)
        }
        else
            k = f;
        var add = col * (k * seen);
        EyeLight += add;
        EyeDir += ld * (add.X + add.Y + add.Z);
    }

    /// <summary>Lamp <paramref name="sub"/> at <paramref name="local"/> on part i: noted when within its reach (the nearest are picked after: AddLights).</summary>
    private static void Offer(Construct c, int i, int sub, Vector3 local, Vector3 colour, Vector3 pos, Quaternion rot, Vector3 eye, float reach, ref int n, ConstructPartDef? light = null, Vector3 half = default, Vector3 face = default)
    {
        ref var p = ref c.Parts[i];
        var rest = p.Pos + Rot24.Apply(p.Rot, local);
        var still = c.FrameOf(p.Seg) == 0;
        var world = still ? pos + Vector3.Transform(rest, rot) : c.SegToWorld(p.Seg, rest);
        // A lamp that throws further (its part's "light" range) counts by how near the eye is to what it lights: a spot by the eye's distance
        // from its beam's axis (a pendant 21 m up lights the floor round you), anything else that much nearer. Not plainly by its extra range:
        // a hall of pendants 25 m off then outranked a cabin's own lamps beside the eye (merge review).
        var dist = Vector3.Distance(world, eye);
        Vector3 stripHalf = default, stripFace = default;
        if (face != Vector3.Zero)
        {
            // (a strip's line and face in the world: turned as the lamp's point is; it counts by the eye's distance from its nearest point,
            // so a whole bar 20 m long is as near as its near end: Karl 2026-11-28, light from the whole bar)
            Vector3 h = Rot24.Apply(p.Rot, half), f = Rot24.Apply(p.Rot, face);
            stripHalf = still ? Vector3.Transform(h, rot) : c.SegToWorld(p.Seg, rest + h) - world;
            stripFace = Vector3.Normalize(still ? Vector3.Transform(f, rot) : c.SegToWorld(p.Seg, rest + f) - world);
            var hh = stripHalf.LengthSquared();
            if (hh > 1e-6f)
                dist = Vector3.Distance(eye, world + stripHalf * Math.Clamp(Vector3.Dot(eye - world, stripHalf) / hh, -1f, 1f));
        }
        var seeT = 0f;
        if (light != null && light.LightRange > _range)
        {
            if (light.LightCone > 0f)
            {
                var aimed = Aimed(p, light);
                var axis = still ? Vector3.Transform(Rot24.Apply(p.Rot, aimed), rot) : Vector3.Normalize(c.SegToWorld(p.Seg, rest + Rot24.Apply(p.Rot, aimed)) - world);
                var t = Math.Clamp(Vector3.Dot(eye - world, axis), 0f, light.LightRange * 0.8f);
                dist = Vector3.Distance(eye, world + axis * t);
                seeT = t;
            }
            else
                dist = MathF.Max(dist - (light.LightRange - _range), 0f);
        }
        if (dist > reach)
            return;
        var at = n;
        if (n >= Most)
        {
            // (full, rare: a lamp nearer than the farthest kept takes its place, so the nearest are never the ones left out)
            Dropped++;
            var far = 0;
            for (var k = 1; k < Most; k++)
                if (BestD[k] > BestD[far])
                    far = k;
            if (BestD[far] <= dist)
                return;
            at = far;
            n--;
        }
        (BestD[at], BestPos[at], BestCol[at], BestReach[at]) = (dist, world, colour, reach);
        BestRange[at] = light?.LightRange ?? 0f;
        BestStrength[at] = light?.LightStrength ?? 1f;
        BestCos[at] = -2f;
        BestDir[at] = BestBodyDir[at] = default;
        BestSeeT[at] = 0f;
        (BestHalf[at], BestFace[at], BestBaked[at]) = (stripHalf, stripFace, _offerBaked);
        if (light is { LightCone: > 0f })
        {
            var bodyDir = Rot24.Apply(p.Rot, Aimed(p, light));
            BestBodyDir[at] = bodyDir;
            BestDir[at] = still ? Vector3.Transform(bodyDir, rot) : Vector3.Normalize(c.SegToWorld(p.Seg, rest + bodyDir) - world);
            BestCos[at] = MathF.Cos(light.LightCone * (MathF.PI / 180f));
            BestSeeT[at] = seeT;
        }
        (BestBody[at], BestPart[at], BestSub[at], BestLocal[at], BestBodyPos[at], BestRot[at]) = (c, i, still ? sub : -1, rest, pos, rot);
        n++;
    }

    /// <summary>
    /// A spot lamp's beam in its part's frame: its part's own (<see cref="ConstructPartDef.LightDir"/>) turned up by its Aim up setting and
    /// round its +y by its Aim round (a Floodlight's, Ship Designer brief C 2026-12-02: a ship's floodlight keeps the designer's aim). Both 0,
    /// or a lamp with no aim settings: the part's own.
    /// </summary>
    public static Vector3 Aimed(in CPart p, ConstructPartDef d)
    {
        if (d.LightCone <= 0f || d.CfgSlot[(int)CfgKey.Pitch] is not (var sp and >= 0) || d.CfgSlot[(int)CfgKey.TargetHeading] is not (var sy and >= 0))
            return d.LightDir;
        var (pitch, yaw) = (p.Cfg[sp], p.Cfg[sy]);
        return pitch == 0f && yaw == 0f ? d.LightDir : Aim(d.LightDir, pitch, yaw);
    }

    /// <summary>A beam <paramref name="dir"/> turned up by <paramref name="pitch"/> (about +x) and then round +y by <paramref name="yaw"/>, degrees.</summary>
    public static Vector3 Aim(Vector3 dir, float pitch, float yaw)
    {
        var up = Vector3.Transform(dir, Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * (MathF.PI / 180f)));
        return Vector3.Normalize(Vector3.Transform(up, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * (MathF.PI / 180f))));
    }

    /// <summary>The Aim up and Aim round (degrees) that turn a part's beam <paramref name="dir"/> (its -z: a Floodlight's) to <paramref name="want"/>, both in the part's frame.</summary>
    public static (float Pitch, float Yaw) AimOf(Vector3 dir, Vector3 want)
    {
        want = Vector3.Normalize(want);
        // (from a beam along -z: up is asin of the wanted y, round is the wanted way's turn from -z about +y; another part beam is taken as -z)
        _ = dir;
        var pitch = MathF.Asin(Math.Clamp(want.Y, -1f, 1f)) * (180f / MathF.PI);
        var yaw = MathF.Abs(want.Y) > 0.9999f ? 0f : MathF.Atan2(-want.X, -want.Z) * (180f / MathF.PI);
        return (MathF.Round(pitch, 1), MathF.Round(yaw, 1));
    }

    /// <summary>A Lamp part's light colour: its Colour setting as its glow shows it, at most 1 a channel, times its Brightness (100%: 1).</summary>
    private static Vector3 LampColour(Construct c, int i, ConstructPartDef d)
    {
        ref var p = ref c.Parts[i];
        var col = ConstructConfig.Rgb(ConstructConfig.Get(p, d, CfgKey.Colour, 0xFFED99));
        var hi = MathF.Max(col.X, MathF.Max(col.Y, col.Z));
        if (hi < 0.05f)
            return Vector3.Zero;
        return col / hi * (ConstructConfig.Get(p, d, CfgKey.Brightness, 100) / 100f);
    }

    private static float _range = Range;

    /// <summary>
    /// Whether a lamp part is lit (interiors phase 11). A plain lamp: while its signal is on. A mains lamp (<see cref="ConstructPartDef.Mains"/>):
    /// while the construct has a battery or plant, its power is on (the pose's flags) and the circuit reaches the lamp (<see cref="CPart.Powered"/>,
    /// from the structure on every peer), and, when a wire switches it, while that wire's source is on (a switch's signal, which poses carry).
    /// So a client needs nothing a lamp: mains lamps are left out of the poses' signals. No allocation but the feed list after a rebuild.
    /// </summary>
    public static bool Lit(Construct c, int i)
    {
        if (i < 0 || i >= c.PartCount)
            return false;
        var d = c.DefOf(i);
        if (d.Logic != CLogic.Lamp || c.Parts[i].Broken)
            return false;
        return d.Mains ? MainsLit(c, i) : c.Parts[i].Out >= 0.5f;
    }

    private static bool MainsLit(Construct c, int i)
    {
        ref var p = ref c.Parts[i];
        if (p.Broken || !c.HasBattery || !c.PowerOn || !p.Powered)
            return false;
        if (c.LampStamp != c.StructStamp)
            Gather(c);
        var f = i < c.MainsFeed.Length ? c.MainsFeed[i] : -1;
        return f < 0 || f < c.PartCount && !c.Parts[f].Broken && c.Parts[f].Out >= 0.5f;
    }

    /// <summary>A body's lamp parts, gathered again after a rebuild (the only allocation: a new list when the parts change).</summary>
    private static void Gather(Construct c)
    {
        c.LampStamp = c.StructStamp;
        // (mains lamps' switch wires: the first wire into each, from a part of this body)
        var mains = false;
        for (var i = 0; i < c.PartCount && !mains; i++)
            mains = c.DefOf(i).Mains;
        if (!mains)
            c.MainsFeed = [];
        else
        {
            if (c.MainsFeed.Length < c.PartCount)
                c.MainsFeed = new int[c.PartCount];
            Array.Fill(c.MainsFeed, -1);
            for (var k = 0; k < c.WireCount; k++)
            {
                ref var w = ref c.Wires[k];
                if (w.To < c.PartCount && w.From < c.PartCount && w.ToPort == 0 && c.MainsFeed[w.To] < 0 && c.DefOf(w.To).Mains)
                    c.MainsFeed[w.To] = w.From;
            }
        }
        var count = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i) is var d && (d.Lamps.Length > 0 || d.Logic == CLogic.Lamp || StripLamps(d).Length > 0))
                count++; // (StripLamps: once per part type, kept only while the type lives)
        if (count == 0)
        {
            c.LampParts = [];
            return;
        }
        var list = new int[count];
        count = 0;
        var more = 0f;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i) is var d && (d.Lamps.Length > 0 || d.Logic == CLogic.Lamp || StripLamps(d).Length > 0))
            {
                list[count++] = i;
                more = MathF.Max(more, d.LightRange - Range);
            }
        c.LampParts = list;
        c.LampReachMore = more;
    }

    /// <summary>
    /// A light strip's lamps: one every this far along it (m), each a line over its share of the strip, this far in front of it (only clear of its
    /// own box: a strip lights its room side alone, so its lamp no longer hangs low to keep a hot spot off the ceiling: Karl's Lighting Lab, 2026-11-27).
    /// </summary>
    public const float StripSpacing = 1.8f, StripDrop = 0.04f;

    /// <summary>One lamp of a light strip, in its part's frame: its middle, colour, half its length along the strip, and the way its face looks (unit).</summary>
    public readonly record struct StripLamp(Vector3 At, Vector3 Colour, Vector3 Half, Vector3 Face);

    private sealed class StripSet(StripLamp[] lamps) { public readonly StripLamp[] Lamps = lamps; }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConstructPartDef, StripSet> Strips = new(); // (weak: a run-time part's type is let go)

    /// <summary>
    /// Karl, 2026-11-21: a ship's ceiling light strips glowed white but lit nothing round them (only its wall lamps were lights), so a
    /// corridor under a bright bar stayed dark. A part's glowing boxes that are pale, flat and facing down (thin in the part's y, at
    /// least 0.12 m2 and 0.6 m long: a ceiling strip, not a screen or a coloured stripe) light the room as a row of lamps, one every
    /// <see cref="StripSpacing"/> along the strip, <see cref="StripDrop"/> under it, in its colour. Worked out once per part type. Each is a
    /// strip light (<see cref="LightGrid.AddStrip"/>): a line over its share of the strip that lights downwards only (Karl's Lighting Lab,
    /// 2026-11-27: as bare bulbs they burnt a hot spot onto the ceiling round each, and the strip's light fell off between them).
    /// </summary>
    public static StripLamp[] StripLamps(ConstructPartDef d)
    {
        if (Strips.TryGetValue(d, out var have))
            return have.Lamps;
        List<StripLamp>? found = null;
        foreach (var b in d.Boxes)
        {
            if (!b.Glow || b.Hidden || b.Glass > 0f)
                continue;
            var col = b.Color;
            var lo = MathF.Min(col.X, MathF.Min(col.Y, col.Z));
            var hi = MathF.Max(col.X, MathF.Max(col.Y, col.Z));
            if (lo < 0.7f || hi - lo > 0.3f || b.Half.Y > 0.03f || b.Half.Y > MathF.Min(b.Half.X, b.Half.Z))
                continue; // (only pale, flat, ceiling-wise strips)
            float sx = b.Half.X * 2f, sz = b.Half.Z * 2f;
            if (sx * sz < 0.12f || MathF.Max(sx, sz) < 0.6f)
                continue;
            var along = sx >= sz ? Vector3.UnitX : Vector3.UnitZ;
            var len = MathF.Max(sx, sz);
            var count = Math.Max(1, (int)MathF.Round(len / StripSpacing));
            var colour = col / hi * 0.9f;
            found ??= new List<StripLamp>();
            var half = along * (len / count * 0.5f);
            for (var k = 0; k < count; k++)
            {
                var t = ((k + 0.5f) / count - 0.5f) * len;
                found.Add(new StripLamp(b.Center + along * t - Vector3.UnitY * (b.Half.Y + StripDrop), colour, half, -Vector3.UnitY));
            }
        }
        var r = found?.ToArray() ?? [];
        Strips.AddOrUpdate(d, new StripSet(r));
        return r;
    }
}
