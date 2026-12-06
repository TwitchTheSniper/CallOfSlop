using System.Numerics;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// A weapon design's numbers and checks (the Weapon Designer's panels, and <c>--weapon-design</c>): its blueprint built loose in a world of
/// its own by the game's own build rules (a part that won't go on, or meets another, refuses it), then read back: its guns' damage, rate,
/// load and reload as the gun step has them (<see cref="CGun"/>), the mass, and how far the works reach behind the plug, so how deep a
/// socket must be (in <see cref="ModuleSocketTable.DepthStep"/>s, at most <see cref="ModuleSocketTable.MostDepth"/>). About ten parts: run
/// on a change, never a frame. Fitting, feeding and firing it on a socket is <c>--weapon-check</c>'s (WeaponCheck.cs).
/// </summary>
public static class WeaponDesignCheck
{
    public readonly record struct GunLine(string Name, float Damage, float Rpm, int Mag, float Reload, bool Ready, string Problem, float Range = 0, float SpreadDeg = 0, float Speed = 0, int OwnMag = 0, float Kick = 0); // (OwnMag: the gun's own load, a ready magazine's share aside; Kick: N s a shot)

    public sealed class Result
    {
        public string? Refused; // why it can't be built at all (null: it builds)
        public int Parts;
        public float Mass;
        public float GunMass; // one gun's own pieces (kg): receiver, barrels, everything bolted to it
        public double Depth; // how deep its socket must be (m)
        public double MostDepth; // the deepest a socket of its size may be
        public string Tag = "";
        public int Missiles; // (ordnance aboard: on its stations and in its magazine)
        public float TurnDegS; // how fast its ring turns it (deg/s; 0: it doesn't turn)
        public (int Lo, int Hi)? SwingCap; // a turret's swing the gunhouse clears, where the asked one meets it (deg; Run builds it again so cut)
        public readonly List<GunLine> Guns = [];
        public readonly List<(bool Ok, string Text)> Checks = [];
        public readonly List<string> Warnings = []; // (what a works may not make: the send still goes, the station says what it waits for)
        public bool Ok => Refused == null && Checks.TrueForAll(c => c.Ok);
    }

    /// <summary>
    /// Builds the design as a station would and reads it. A turret whose gunhouse meets the guns as they swing is not refused: its swing is
    /// cut to what the gunhouse clears (<see cref="WeaponDesign.CapMin"/>, Sean 2026-12-06), and it is read again so built.
    /// </summary>
    public static Result Run(WeaponDesign d)
    {
        if (d.Mount != WeaponMount.Turret || d.Pivot == PivotKind.Fixed)
            return RunOnce(d);
        (d.CapMin, d.CapMax) = (-WeaponDesign.NoCap, WeaponDesign.NoCap); // (asked afresh: a change may have freed the swing)
        var res = RunOnce(d);
        if (res.SwingCap is not var (lo, hi))
            return res;
        (d.CapMin, d.CapMax) = (lo, hi);
        res = RunOnce(d);
        if (res.SwingCap != null) // (cut, and still meeting: never so, by the sweep's whole degrees; said rather than built)
            res.Checks.Add((false, $"its gunhouse meets the guns even at {lo} to {hi} deg: a smaller gun or piece, or no gunhouse"));
        else if (d.Capped)
            res.Checks.Add((true, $"its gunhouse stops the guns at {d.SwingBuilt.Min} to {d.SwingBuilt.Max} deg (asked {d.ElevMin} to {d.ElevMax}): a smaller gun or piece, or another gunhouse, swings them further"));
        return res;
    }

    private static Result RunOnce(WeaponDesign d)
    {
        var res = new Result();
        if (d.Refusal() is { } why)
        {
            res.Refused = why;
            return res;
        }
        ConstructBuild.Blueprint bp;
        try
        {
            bp = ConstructBuild.ParseBlueprint(d.Text(0), $"{d.Name}.json");
        }
        catch (ConstructPartException e)
        {
            res.Refused = $"its blueprint doesn't read: {e.Message}";
            return res;
        }
        var world = new ConstructWorld { CreativeRecycling = true };
        var c = ConstructBuild.Build(world, bp, new Vector3(0, 0, 0), Quaternion.Identity, out var whyNot);
        if (c == null)
        {
            res.Refused = $"it doesn't build: {whyNot}";
            return res;
        }
        // (the rounds it is designed to fire, brief 3: a fitted gun takes its type from its store as it loads; here the numbers are read as loaded with it)
        if (d.Kit is { Ammo.Length: > 0 } ka && Array.IndexOf(ConstructAmmo.Types, ka.Ammo) is var ammo and >= 0)
            for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).IsReceiverGun)
                    c.Parts[i].AmmoType = (byte)(ammo + 1);
        c.Dirty = true;
        c.Rebuild();
        res.Parts = c.PartCount;
        res.Mass = c.Mass;
        var plug = ConstructEdits.RootPlug(c);
        var mi = plug < 0 ? -1 : ModuleSockets.ModuleOfPart(c, plug);
        if (mi < 0)
        {
            res.Refused = "it reads as no module (no plug at its root)";
            return res;
        }
        var m = c.Modules[mi];
        var table = ModuleSocketTable.Current;
        res.Tag = ModuleSocketTable.TagNames[(int)m.Primary];
        var behind = -m.Min.Y; // (the plug's rest frame: its face at y 0, the works below; as WeaponCheck reads it)
        res.Depth = d.Mount == WeaponMount.Casemate
            ? MathF.Ceiling(d.CollarHeight / table.DepthStep - 0.001f) * table.DepthStep // (a casemate's well: as deep as its collar is tall, so the lip meets the hull)
            : d.Style == "Proud" ? 0 : MathF.Ceiling((behind + 0.1f) / table.DepthStep) * table.DepthStep;
        res.MostDepth = table.MostDepth(Math.Min(d.W, d.L));
        for (var k = 0; k < c.GunCount; k++)
        {
            ref readonly var g = ref c.Guns[k];
            var (dmg, rpm) = g.RoundNumbers; // (a fine bore's: its rounds past one shot a tick, each its share of damage)
            res.Guns.Add(new GunLine(d.Kit != null ? WeaponDesign.PieceWords(c.DefOf(g.Part).Name) : c.DefOf(g.Part).Name, g.Def == null ? 0 : dmg * Math.Max(1, g.Shots), rpm, (int)MathF.Round(g.Mag * MathF.Max(1, g.RateScale)), g.ReloadTicks / (float)World.TickRate, g.Ready, g.Problem,
                g.MaxRange, g.Spread * 2 * 180 / MathF.PI, g.RoundV, g.Def?.Mag ?? 0, g.Kick / MathF.Max(1, g.RateScale)));
        }
        for (var i = 0; i < c.PartCount; i++)
        {
            if (c.DefOf(i).Name.StartsWith(Ordnance.Prefix, StringComparison.Ordinal))
                res.Missiles++;
            if (c.DefOf(i).Role is PartRole.Gun or PartRole.GunPart)
                res.GunMass += c.PartMass(i);
        }
        if (c.GunCount > 1)
            res.GunMass /= c.GunCount;
        // The footprint: nothing past the plug's sides (a socket's room is its plug's square or circle; ModuleSockets.OutOfRoom).
        var plugDef = c.DefOf(plug);
        var pAt = c.Parts[plug].Pos; // (built at the origin unturned, the plug unturned at its root: the body's frame is the plug's, shifted)
        var side = MathF.Max(MathF.Max(pAt.X + plugDef.BoundsMin.X - m.Min.X, m.Max.X - pAt.X - plugDef.BoundsMax.X), MathF.Max(pAt.Z + plugDef.BoundsMin.Z - m.Min.Z, m.Max.Z - pAt.Z - plugDef.BoundsMax.Z));
        if (d.Mount == WeaponMount.Turret)
        {
            // A turret's head turns in front of the plate: its swing is checked against the ship when fitted (ModuleSweep), so only what hangs behind is held to the plug (brief 1).
            var f = d.Fit();
            res.Checks.Add((true, $"it sweeps {f.Swept:0.00} m round its axis ({f.BodyR:0.00} m without the barrels): keep that clear round its socket"));
        }
        else
        res.Checks.Add((side < 0.02f, side < 0.02f ? $"inside its plug's {(d.Round ? $"{d.D} m circle" : $"{d.W}x{d.L} m square")}" : $"it sticks out {side:0.00} m past the plug's side: a {d.SocketName} won't take it (a bigger mount will)"));
        // A gun built from pieces: each piece a station puts on stays in the socket's room (the footprint, W x L metres round the plug's
        // middle, and the room's side clearance: ModuleSockets.Room), or the station refuses it (ModuleSockets.PlaceRefusal: a muzzle
        // device past a round plug's edge). Turned turrets keep inside, as the room is the footprint's square.
        if (d.Kit != null && d.Mount != WeaponMount.Turret)
        {
            var mid = pAt + (plugDef.BoundsMin + plugDef.BoundsMax) * 0.5f;
            var room = new Vector3(d.W * 0.5f, 0, d.L * 0.5f) + new Vector3(d.Style == "Proud" ? table.Side : ModuleCut.WellSide);
            var past = 0f;
            var what = "";
            for (var i = 0; i < c.PartCount; i++)
            {
                if (c.DefOf(i).Role is not (PartRole.GunPart or PartRole.Gun))
                    continue;
                c.PartBounds(i, out var lo, out var hi);
                var o = MathF.Max(MathF.Max(mid.X - room.X - lo.X, hi.X - mid.X - room.X), MathF.Max(mid.Z - room.Z - lo.Z, hi.Z - mid.Z - room.Z));
                if (o > past)
                    (past, what) = (o, c.DefOf(i).Name);
            }
            res.Checks.Add((past < 0.006f, past < 0.006f ? "its gun's pieces are inside the socket's room" : $"the {WeaponDesign.PieceWords(what)} reaches {past:0.00} m past the socket's room: a shorter barrel, or no muzzle device"));
        }
        // A gun along the socket's normal (a casemate's, a spinal mount's) has its muzzle out past the hull: past a casemate's lip, past a spinal mount's face.
        if (d.Mount is WeaponMount.Casemate or WeaponMount.Spinal)
        {
            var face = pAt.Y + plugDef.BoundsMax.Y + (d.Mount == WeaponMount.Casemate ? d.CollarHeight : 0);
            for (var k = 0; k < c.GunCount; k++)
            {
                ConstructWeapons.MuzzleWorld(c, k, out var muzzle, out _);
                var out_ = muzzle.Y - face;
                res.Checks.Add((out_ > 0.05f, out_ > 0.05f ? $"the {c.DefOf(c.Guns[k].Part).Name}'s muzzle is {out_:0.00} m out past the hull" : $"the {c.DefOf(c.Guns[k].Part).Name} is too short: its muzzle is {-out_:0.00} m inside the hull ({(d.Mount == WeaponMount.Spinal ? "the cradle wants a long gun" : "under the collar's lip")})"));
            }
        }
        var want = d.Mount == WeaponMount.Launcher ? ModTag.Missile : ModTag.Turret;
        res.Checks.Add((m.Primary == want, $"reads as a {res.Tag} module on a {(d.Round ? $"{d.D} m round" : $"{d.W}x{d.L}")} plug"));
        if (d.Style == "Proud")
        {
            var past = behind + c.DefOf(plug).BoundsMin.Y; // (past the plug's own back, which a Proud socket's plate takes)
            res.Checks.Add((past < 0.05f, past < 0.05f ? "nothing reaches behind the plug: a Proud socket holds it" : $"it reaches {past:0.00} m behind the plug's back, where a Proud socket's hull is"));
        }
        else
            res.Checks.Add((res.Depth <= res.MostDepth, res.Depth <= res.MostDepth
                ? d.Mount == WeaponMount.Casemate
                    ? $"its collar stands {d.CollarHeight:0.00} m: a well {res.Depth:0.00} m deep sets its lip at the hull (at most {res.MostDepth:0.##} m)"
                    : $"its works reach {behind:0.00} m behind the plug: a socket {res.Depth:0.00} m deep holds it (at most {res.MostDepth:0.##} m)"
                : $"it needs a socket {res.Depth:0.00} m deep, past the deepest {d.SocketName} ({res.MostDepth:0.##} m)"));
        if (d.Mount == WeaponMount.Launcher)
            res.Checks.Add((res.Missiles == d.Missiles, $"{res.Missiles} missile(s) aboard ({d.Missiles} asked)"));
        else
            res.Checks.Add((c.GunCount == d.GunCount, $"{c.GunCount} gun(s) on the mount"));
        foreach (var g in res.Guns)
            if (g.Problem.Length > 0 && !g.Problem.Contains("feed", StringComparison.OrdinalIgnoreCase) && !g.Problem.Contains("magazine", StringComparison.OrdinalIgnoreCase))
                res.Checks.Add((false, $"the {g.Name}: {g.Problem}"));
        // Makeable: each kind of part has a maker on a works' machines (a press preset, a bake kit, a press chain), as a station's order
        // routes it (WorkOrders.CatalogueMaker); an Assembler's part is brought by hand, or made where an Assembler stands.
        var seen = new HashSet<int>();
        for (var i = 0; i < c.PartCount; i++)
        {
            var pd = c.DefOf(i);
            if (!seen.Add(pd.Id))
                continue;
            if (pd.Role == PartRole.GunPart && (pd.CreativeOnly || Parts.Find(pd.GunPartName) is { } gbp && ConstructWeaponParts.Current.CreativeOnly.Contains(gbp.Category)))
                res.Warnings.Add($"the {pd.Name} is Creative only: a Survival station won't fit it");
            else if (TurretPieces.IsName(pd.Name))
                res.Warnings.Add($"the turret's {pd.Name[TurretPieces.Prefix.Length..pd.Name.IndexOf(' ', TurretPieces.Prefix.Length)]} is made to its gun: no works machine makes it yet, so a station waits for it to be brought (Creative builds it)");
            else if (Pressed.SpecOf(pd.Name) is { Preset: null } spec) // (a sized piece: a press makes it to order by its key, WorkOrders.CatalogueMaker)
            {
                var across = Pressed.Across(spec.Blank);
                res.Warnings.Add($"the {spec.Pattern.Label} {across / 100f:0.0#} m across{(spec.BoreMm > 0 ? $" ({spec.BoreMm:0.#} mm bore, on its die's least body)" : "")} is pressed to order: a {Pressed.ClassWord(Pressed.PressClass(across))} Press with a {Pressed.ClassWord(Pressed.PressClass(across))} {spec.Die.Family} Die makes it{(spec.BoreMm > 0 ? ", the bore from its order" : "")}");
            }
            else if (!(BakeKits.Has(pd) && BakeKits.OffAssembler(pd)) && PressTable.Current.PresetKeyOf(pd) == null) // (WorkOrders.CatalogueMaker's rule: an oven's kit, a press's preset, else an Assembler's)
                res.Warnings.Add($"the {pd.Name} is an Assembler's part: no press or oven at a works makes it, so bring it to the station by hand");
        }
        // A turret's ring and loaders, sized or not: what they are rated (the press's curves through S, M and L for a sized one).
        for (var i = 0; d.Mount == WeaponMount.Turret && i < c.PartCount; i++)
        {
            var pd = c.DefOf(i);
            if (ConstructWorks.IsRing(pd))
            {
                res.TurnDegS = pd.MotorSpeed * 180 / MathF.PI;
                res.Checks.Add((true, $"its ring is {(pd.BoundsMax.X - pd.BoundsMin.X):0.0#} m across: {pd.MotorStrength:0} N m, {pd.MotorSpeed * 180 / MathF.PI:0} deg/s"));
            }
            else if (pd.WorksKind == WorksKind.Loader)
                res.Checks.Add((true, $"its Autoloader serves {pd.WorksServes:0.##} gun{(pd.WorksServes == 1 ? "" : "s")} of {d.GunCount}"));
        }
        if (d.Mount == WeaponMount.Turret)
            Swing(c, res);
        if (d.Mount == WeaponMount.Turret && !d.Loader)
            res.Checks.Add((true, "no autoloader: the guns reload at their own pace"));
        return res;
    }

    /// <summary>
    /// The guns' swing (a turret's): what rides the Gun Trunnion's leaf turned through its elevation range in 5 deg steps, each solid box
    /// against every solid box that stays (pedestals, gunhouse, floor; not the trunnion's hidden seat post). The first meeting is a failed
    /// check (the gun would clip the gunhouse or the floor as it lifts).
    /// </summary>
    private static void Swing(Construct c, Result res)
    {
        var j = -1;
        for (var k = 0; k < c.JointCount; k++)
            if (TurretPieces.IsPivot(c.DefOf(c.Joints[k].Hinge)))
                j = k;
        if (j < 0)
            return;
        ref readonly var jt = ref c.Joints[j];
        var leaf = c.LeafSegOf(j);
        var moving = new List<(int Part, Vector3 C, Vector3 H)>();
        var still = new List<(int Part, Vector3 C, Vector3 H)>();
        for (var i = 0; i < c.PartCount; i++)
            for (var b = 0; b < c.SolidCount(i); b++)
            {
                if (i == jt.Hinge && b < c.DefOf(i).Boxes.Length && c.DefOf(i).Boxes[b].Hidden)
                    continue; // (the trunnion's hidden post under its leaf socket: a seat no one sees, which the guns' breech passes as it lifts)
                c.SolidBox(i, b, out var centre, out var half);
                (c.Parts[i].Seg == leaf ? moving : still).Add((i, centre, half));
            }
        var axis = Vector3.Normalize(jt.Axis);
        var pivot = jt.Pivot;
        var hit = -1;
        int Meets(float a) // (the moving box that meets a still one at angle a, else -1; the still one's part in hit)
        {
            var q = Quaternion.CreateFromAxisAngle(axis, a);
            for (var m = 0; m < moving.Count; m++)
            {
                var centre = pivot + Vector3.Transform(moving[m].C - pivot, q);
                for (var s = 0; s < still.Count; s++)
                    if (Overlap(centre, moving[m].H, q, still[s].C, still[s].H))
                    {
                        hit = still[s].Part;
                        return moving[m].Part;
                    }
            }
            return -1;
        }
        var steps = Math.Max(1, (int)MathF.Ceiling((jt.Max - jt.Min) / (5 * MathF.PI / 180)));
        var met = false;
        for (var n = 0; n <= steps && !met; n++)
            met = Meets(jt.Min + (jt.Max - jt.Min) * n / steps) >= 0;
        if (!met)
        {
            res.Checks.Add((true, $"the guns swing clear from {jt.Min * 180 / MathF.PI:0} to {jt.Max * 180 / MathF.PI:0} deg"));
            return;
        }
        // Something meets: level, it is refused; else the swing either way up to the last whole degree that clears (Sean, 2026-12-06: the
        // turret is built, its swing cut to what the gunhouse allows; Run reads it again so built).
        if (Meets(0) is var mp and >= 0)
        {
            res.Checks.Add((false, $"level, the {WeaponDesign.PieceWords(c.DefOf(mp).Name)} meets the {c.DefOf(hit).Name}: a smaller gun or piece, or no gunhouse"));
            return;
        }
        int Clear(float end, int sign)
        {
            var most = (int)MathF.Floor(MathF.Abs(end) * 180 / MathF.PI + 1e-3f);
            for (var deg = 1; deg <= most; deg++)
                if (Meets(sign * deg * MathF.PI / 180) >= 0)
                    return sign * (deg - 1);
            return sign * most;
        }
        var lo = jt.Min < 0 ? Clear(jt.Min, -1) : (int)MathF.Round(jt.Min * 180 / MathF.PI);
        var hi = jt.Max > 0 ? Clear(jt.Max, 1) : (int)MathF.Round(jt.Max * 180 / MathF.PI);
        res.SwingCap = (lo, hi);
    }

    /// <summary>Does a box turned by <paramref name="q"/> (centre, half sizes) meet an axis-aligned one? The separating axis test, 1 mm grace.</summary>
    private static bool Overlap(Vector3 ac, Vector3 ah, Quaternion q, Vector3 bc, Vector3 bh)
    {
        Vector3[] a = [Vector3.Transform(Vector3.UnitX, q), Vector3.Transform(Vector3.UnitY, q), Vector3.Transform(Vector3.UnitZ, q)];
        Vector3[] b = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ]; // (a check run on a change, never a tick: it may allocate)
        var t = bc - ac;
        bool Apart(Vector3 l)
        {
            if (l.LengthSquared() < 1e-8f)
                return false;
            var ra = ah.X * MathF.Abs(Vector3.Dot(a[0], l)) + ah.Y * MathF.Abs(Vector3.Dot(a[1], l)) + ah.Z * MathF.Abs(Vector3.Dot(a[2], l));
            var rb = bh.X * MathF.Abs(l.X) + bh.Y * MathF.Abs(l.Y) + bh.Z * MathF.Abs(l.Z);
            return MathF.Abs(Vector3.Dot(t, l)) > ra + rb - 0.001f * l.Length();
        }
        for (var i = 0; i < 3; i++)
            if (Apart(a[i]) || Apart(b[i]))
                return false;
        for (var i = 0; i < 3; i++)
            for (var k = 0; k < 3; k++)
                if (Apart(Vector3.Cross(a[i], b[k])))
                    return false;
        return true;
    }
}
