using System.Numerics;

namespace CallOfSlop.VehicleKit.Generators;

/// <summary>
/// The walking dragline, a digging rig (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Rigs: draglines, shovels and grabs"). As on a real
/// one, the house carries the Walking Shoes and the Tub is the base: here the house's spine is the body, a Turntable 3x3 Medium hangs under it upside down and
/// the Tub stands on the turntable's leaf, so the slew lever turns the house on the Tub sitting on the ground, and the shoes (hung from the house's cross beams,
/// their pads just over the Tub's bottom) walk it the way the house faces. Two Lattice Booms are welded end to end up from the spine's front at
/// <see cref="BoomDegrees"/>, a Sheave on the tip. The hoist drum faces up the boom to the sheave; the drag drum faces forward through a Fairlead hung low
/// under the right front cross beam. A Militia Dragline Bucket (<see cref="DraglineBucket"/>) spawns with it under the sheave, its hoist eye on the hoist rope and its drag eye on the drag rope.
/// A Small Genset feeds the drums and shoes. Four Analog Levers beside the seat, each centred to stop: hoist, drag, slew, walk (forward: reel in, reel in, right, forward).
/// </summary>
public sealed class Dragline(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Dragline";
    public override IReadOnlyList<int> Seeds => [1];

    /// <summary>The boom's angle up from level (steep enough that the sheave is inside the up-facing hoist drum's 60-degree cone).</summary>
    public const float BoomDegrees = 45;

    /// <summary>The base: a Tub pressed 4 m across (the catalogue one, 2 m, let a hung bucket on a 6 m reach tip the house over its rim).</summary>
    public const string Tub = "Pressed Part (plate.tub plate 400x25x400 steel)";

    /// <summary>The slew lever's signal at full throw: the turntable's speed times this (a full signal swings the house at about 80 degrees a second).</summary>
    public const double SlewSignal = 0.2;

    /// <summary>Checked as built and standing, as a towed body is (it has no wheels to drive: <see cref="DigRigCheck"/> walks it).</summary>
    public override VehicleCheckOptions? Checks => new() { Towed = true, MaxParts = 120, MaxMass = 12000, MinMass = 3000, MaxSideFill = 1, MaxTopFill = 1, MinStability = 0 };

    public override void Build(Vehicle v)
    {
        v.Description = "A walking dragline. From the seat, the four levers beside it (centred: stopped) work the hoist rope, the drag rope, the slew and the walk. "
                        + "Pay out the hoist to set the bucket down out in front, reel in the drag to pull it through the ground towards you, "
                        + "stop short of the Tub, then hoist it up while paying the drag out slowly, slew round and pay out the drag to tip it.";
        IVehicleGenerator bucket = new DraglineBucket(v.Style);
        v.Tow = VehicleRegistry.BlueprintName(bucket, bucket.Seeds[0]); // (its bucket: coupled to the drums' ropes as it spawns, ConstructBuild.SpawnTow)
        var d = v.Dice.Fork("shape");
        var up = Vector3.UnitY;
        // ---- The house's spine (the body), a post under its middle, the turntable upside down on the post and the Tub on the turntable's leaf.
        var spine = v.Root("Square Beam 2 m", new Vector3(0, 1.175f, 0), new Orient(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY));
        var post = v.Onto(spine, "-y3", "Square Beam 0.5 m", "+z", 0); // (the shoes' pads 0.1 m over the Tub's bottom: off the ground until they step, and both within reach of it on a side slope, or one shoe lifts too little to push)
        var table = v.Onto(post, "-z", "Turntable 3x3 Medium", "base", 0);
        var foot = v.Onto(table, "top", "Adapter Medium to Small", "front2.2", 0); // (the pressed Tub's sockets are medium)
        var tub = v.Onto(foot, "back", Tub, "top", 0);
        // ---- Ballast over the Tub: four Small Ballast Slabs stacked on the spine over the post (4.4 t, so the bucket's ropes don't pull the house over).
        var ballast = new List<VPart> { v.Onto(spine, "+y3", "Small Ballast Slab", "-y", 0) };
        for (var k = 1; k < 4; k++)
            ballast.Add(v.Onto(ballast[^1], "+y", "Small Ballast Slab", "-y", 0));
        // ---- The cross beams: one at the post (the shoes hang under it, the fairlead on it), one at the spine's back (the drag drum, the genset).
        VPart Arm(string socket, float side) => v.Onto(spine, socket, "Square Beam 2 m", "-z", Trencher.SpinFor(v, spine, socket, "Square Beam 2 m", "-z", Vector3.UnitY, Vector3.UnitY));
        var frontR = Arm("+x3", 1);
        var frontL = Arm("-x3", -1);
        var outR = v.Onto(frontR, "+z", "Square Beam 0.75 m", "-z", 0); // (out past the Tub's rim: the shoes hang beside it)
        var outL = v.Onto(frontL, "+z", "Square Beam 0.75 m", "-z", 0);
        var backR = Arm("+x7", 1);
        var backL = Arm("-x7", -1);
        var armY = v.SocketPoint(frontR, "-y0").Y;
        var midZ = v.SocketPoint(spine, "-y3").Z;
        var backZ = v.SocketPoint(spine, "+x7").Z;
        // ---- The shoes, hung by their tops under the front cross beams, their own +z forward: both step the way the house faces.
        var shoes = new List<VPart>();
        foreach (var (arm, x) in new[] { (outR, 2.5f), (outL, -2.5f) })
            shoes.Add(v.Stand("Walking Shoe", new Vector3(x, armY, midZ), new Orient(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY), arm, "+y", 0.2f));
        // ---- The boom: two Lattice Booms end to end up from the spine's front top, the Sheave on the tip, each welded to the spine (a freeform weld holds to the body).
        var dir = new Vector3(0, MathF.Sin(BoomDegrees * MathF.PI / 180), -MathF.Cos(BoomDegrees * MathF.PI / 180));
        var heel = v.SocketPoint(spine, "-z") + new Vector3(0, 0.25f, 0.2f);
        var along = new Orient(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY);
        var boom1 = v.Weld("Lattice Boom", spine, heel + dir * 2f + new Vector3(0.13f, 0, 0), along, BoomDegrees, 0, 0);
        var boom2 = v.Weld("Lattice Boom", spine, heel + dir * 6f + new Vector3(0.13f, 0, 0), along, BoomDegrees, 0, 0);
        var tipAt = heel + dir * 8f;
        var sheave = v.Weld("Sheave", spine, tipAt + new Vector3(0, 0.15f, 0.2f), along, 0, 0, 0);
        // ---- The hoist drum on the spine's back, facing up the boom; the drag drum on the right back beam facing forward through the fairlead.
        var hoist = v.Put("Hoist Drum", new Vector3(0.25f, v.SocketPoint(spine, "+y6").Y + 0.375f, v.SocketPoint(spine, "+y6").Z), new Orient(Vector3.UnitZ, up, Vector3.UnitX, Vector3.UnitX), 0.3f, spine);
        var drag = v.Put("Hoist Drum", new Vector3(1.25f, armY + 0.25f + 0.35f, backZ), new Orient(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, up), 0.3f, backR);
        // The fairlead hangs low under the right front beam on a short post, just clear of the Tub: the lower the drag rope leads, the flatter it pulls the
        // bucket along the ground (from the beam's height the pull reared the bucket up on its lip before it could fill).
        var hangAt = Enumerable.Range(0, 8).Select(k => $"-y{k}").MinBy(sk => MathF.Abs(v.SocketPoint(frontR, sk).X - 1.25f))!;
        var hanger = v.Onto(frontR, hangAt, "Square Beam 0.25 m", "+z", 0);
        var hangLow = v.SocketPoint(hanger, "-z");
        var lead = v.Put("Fairlead", new Vector3(hangLow.X, hangLow.Y - 0.24f, midZ), new Orient(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, -up), 0.3f, hanger);
        // ---- Power: a Small Genset on the left back beam, its tank on top, a battery beside.
        var genset = v.Put("Small Genset", new Vector3(-1.25f, armY + 0.25f + 0.375f, backZ), Orient.Forward, 0.3f, backL);
        var tank = v.Onto(genset, "+y", "Fuel Tank", "-y", 0);
        v.Link("pipe", tank, genset, null, "Fuel in", laid: true);
        var battery = v.Onto(genset, "-x", "Battery", "+x", 0);
        // ---- The seat on the left front beam facing forward, its four levers on the beam beside it.
        var seat = v.Put("Seat", new Vector3(-1.25f, armY + 0.25f + 0.3f, midZ), Orient.Forward, 0.3f, frontL);
        v.Seats.Add(seat);
        VPart Lever(float x, double range)
        {
            var l = v.Put("Analog Lever", new Vector3(x, armY + 0.25f + 0.1f, midZ), Orient.Forward, 0.3f, x < 0 ? frontL : frontR);
            v.Config(l, ("low", -range), ("high", range), ("value", 0.5));
            return l;
        }
        var hoistLever = Lever(-0.75f, 1);
        var dragLever = Lever(-0.5f, 1);
        var slewLever = Lever(0.5f, SlewSignal);
        var walkLever = Lever(0.75f, 1);
        v.Wire(hoistLever, hoist);
        v.Wire(dragLever, drag);
        v.Wire(slewLever, table);
        foreach (var s in shoes)
            v.Wire(walkLever, s);

        // ---- Paint.
        var paint = d.Fork("paint");
        v.PaintAll([spine, post, frontR, frontL, outR, outL, backR, backL, boom1, boom2, hanger], "body", paint);
        v.PaintAll([table, foot, tub, sheave, hoist, drag, lead, genset, battery, .. shoes], "frame", paint);
        v.PaintAll([tank, .. ballast], "body", paint);
    }
}

/// <summary>The Dragline's bucket, its own body: a Dragline Bucket with a Tow Eye on its hoist socket and one on its right drag socket (the ropes' eyes).</summary>
public sealed class DraglineBucket(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Dragline Bucket";
    public override IReadOnlyList<int> Seeds => [1];
    public override VehicleCheckOptions? Checks => new() { Towed = true, MaxParts = 10, MinMass = 100, MaxMass = 2000 };

    public override void Build(Vehicle v)
    {
        v.Description = "A dragline's bucket: its hoist eye on top, its drag eye on the right chain. A Militia Dragline's drums couple to it.";
        var bucket = v.Root("Dragline Bucket", new Vector3(0, 1, 0), Orient.Forward);
        var hoistEye = v.Onto(bucket, "hoist", "Tow Eye", "bottom", 1); // (across the lug: the two are as wide)
        var dragEye = v.Onto(bucket, "dragR", "Tow Eye", "-x", 0); // (the fairlead's side: a rope across the bucket yaws it as it pulls)
        v.PaintAll([bucket], "frame", v.Dice.Fork("paint"));
        _ = (hoistEye, dragEye);
    }
}
