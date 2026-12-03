using System.Numerics;

namespace CallOfSlop.VehicleKit.Generators;

/// <summary>
/// The bucket wheel excavator, a digging rig (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Bucket wheels and ladders"): a compact one
/// in the medium size class. A cross girder on two Medium Bogies, each on a Medium Hub Motor (skid steered from the seat, no shafts); a Turret Ring pressed 3.2 m across on it
/// (through size adapters) slews the house; the house girder carries a Motor Hinge Medium at its front luffing a pressed 4 m Box Boom with a Bucket Wheel Hub
/// and the stock 6 m Bucket Wheel at its tip, and at its back a counter girder with the Medium Genset, its bunker and a Ring Chute, the discharge: the wheel
/// hands what it cuts to the chute (the body's nearest), which drops it off its lip into a hauler's bed backed under it, or onto the ground.
/// Q and E slew the house, the lever luffs the boom, the switch runs the wheel.
/// </summary>
public sealed class WheelExcavator(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Wheel Excavator";
    public override IReadOnlyList<int> Seeds => [1];

    /// <summary>The boom: the Box Boom pressed 4 m long (the catalogue one is 12 m), so the Motor Hinge Medium's 500 kN m holds the wheel out.</summary>
    public const string Boom = "Pressed Part (beam.boxboom hollow 120x150x400 steel)";

    /// <summary>The slew: a Turret Ring pressed 3.2 m across (about 195 kN m; the catalogue L, 2.4 m and 100 kN m, let a 45 t house swing).</summary>
    public const string Ring = "Pressed Part (actuator.turretring solid 320x320x200 steel)";

    /// <summary>The luff's range, degrees from level: up to <see cref="LuffUp"/>, down to <see cref="LuffDown"/> (the wheel's lips about 1.5 m into the ground).</summary>
    public const float LuffUp = 25, LuffDown = 35;

    public override VehicleCheckOptions? Checks => new() { SkidSteers = true, HubMotors = true, MaxParts = 300, MaxMass = 120000, MinDistance = 4, MinTurn = 10, MinStability = 0.3f, MaxYawDrift = 30 };

    public override void Build(Vehicle v)
    {
        v.Description = "A compact bucket wheel excavator. Drive it from the seat (A and D turn it on its tracks); Q and E slew the house; "
                        + "the lever luffs the boom (forward: down), the switch runs the wheel. Lower the turning wheel into the face and slew across it: "
                        + "what it cuts goes to the Ring Chute at the back, which drops it into a hauler backed under it.";
        var d = v.Dice.Fork("shape");

        // ---- The undercarriage: a cross girder at the tracks' axle height, a Medium Hub Motor on each end and a Medium Bogie on each.
        var cross = v.Root("Medium Girder 3 m", new Vector3(0, 1.5f, 0), new Orient(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, Vector3.UnitY));
        var bogies = new List<VPart>();
        foreach (var end in new[] { "-z", "+z" })
        {
            var hub = v.Onto(cross, end, "Medium Hub Motor", "mount", Trencher.SpinFor(v, cross, end, "Medium Hub Motor", "mount", Vector3.UnitY, Vector3.UnitY));
            var bogie = v.Onto(hub, "axle", "Medium Bogie", "axle", Trencher.SpinFor(v, hub, "axle", "Medium Bogie", "axle", Vector3.UnitZ, Vector3.UnitZ));
            v.Wheels.Add(bogie);
            bogies.Add(hub);
        }

        // ---- The slew: an adapter on the girder's middle, the Turret Ring on it, an adapter turned over on the ring's top for the house.
        var under = v.Onto(cross, "+y.0.1", "Adapter Medium to Small", "back", 0);
        var ring = v.Onto(under, "front2.2", Ring, "base", 0);
        var over = v.Onto(ring, "top", "Adapter Medium to Small", "front2.2", 0);
        var riser = v.Onto(over, "back", "Medium Column 1 m", "-y", 0); // (a metre up: the wheel's lips clear the ground with the boom level)
        var house = v.Onto(riser, "+y", "Medium Girder 3 m", "-y.0.1", Trencher.SpinFor(v, riser, "+y", "Medium Girder 3 m", "-y.0.1", Vector3.UnitZ, Vector3.UnitZ));

        // ---- The boom: a Motor Hinge Medium on the house's front end, its leaf forward and its axis across; the Box Boom out forward from its leaf,
        // the Bucket Wheel Hub on the boom's tip and the wheel on the hub's left side.
        var luff = v.Onto(house, "-z", "Motor Hinge Medium", "base", Trencher.SpinFor(v, house, "-z", "Motor Hinge Medium", "base", Vector3.UnitY, -Vector3.UnitX)); // (its axis to the left: a positive angle lowers the boom)
        // (a pressed piece has small sockets: an adapter each end of the boom)
        var root = v.Onto(luff, "leaf", "Adapter Medium to Small", "back", 0);
        var boom = v.Onto(root, "front2.2", Boom, "-z", Trencher.SpinFor(v, root, "front2.2", Boom, "-z", Vector3.UnitY, Vector3.UnitY));
        var tip = v.Onto(boom, "+z", "Adapter Medium to Small", "front2.2", 0);
        var hubPart = v.Onto(tip, "back", "Bucket Wheel Hub", "+z", Trencher.SpinFor(v, tip, "back", "Bucket Wheel Hub", "+z", Vector3.UnitX, Vector3.UnitX));
        var wheel = v.Onto(hubPart, "-x", "Bucket Wheel", "+x", 0);
        v.Config(luff, ("min", -(double)LuffUp), ("max", (double)LuffDown));

        // ---- The counter girder out behind the house: the genset on it, the bunker on the genset, the Ring Chute at its end over the hauler's bay.
        var tail = v.Onto(house, "+z", "Medium Girder 4 m", "-z", Trencher.SpinFor(v, house, "+z", "Medium Girder 4 m", "-z", Vector3.UnitY, Vector3.UnitY));
        var genset = v.Onto(tail, "+y.0.0", "Medium Genset", "-y", 0);
        var bunker = v.Onto(genset, "+y", "Medium Fuel Bunker", "-y", 0);
        v.Link("pipe", bunker, genset, null, "Fuel in", laid: true);
        var chute = v.Onto(tail, "+y.0.3", "Ring Chute", "-y", Trencher.SpinFor(v, tail, "+y.0.3", "Ring Chute", "-y", Vector3.UnitZ, Vector3.UnitZ));

        // ---- The cab on the house's top: a seat on an adapter, the Driving Module beside it, the luff lever and the wheel's switch.
        var deck = v.Onto(house, "+y.0.0", "Adapter Medium to Small", "back", 0);
        var seat = v.Onto(deck, "front2.2", "Seat", "bottom", Trencher.SpinFor(v, deck, "front2.2", "Seat", "bottom", -Vector3.UnitZ, -Vector3.UnitZ));
        v.Seats.Add(seat);
        var module = v.Onto(deck, "front0.2", "Driving Module", "-y", 0);
        v.Wire(seat, module);
        foreach (var hub in bogies)
            v.Wire(module, hub);
        v.Link("data", module, ring, "roll", null);
        var lever = v.Onto(deck, "front4.1", "Analog Lever", "-y", 0);
        v.Config(lever, ("low", -1.0), ("high", 1.0), ("value", Math.Round(LuffUp / (LuffUp + LuffDown), 3))); // (where it starts: the boom level, as built)
        v.Wire(lever, luff);
        var run = v.Onto(deck, "front4.3", "Switch", "-y", 0);
        v.Wire(run, wheel);
        var battery = v.Onto(deck, "front0.4", "Battery", "-y", 0);

        // ---- Paint.
        var paint = d.Fork("paint");
        v.PaintAll([boom, house, tail, cross, riser], "body", paint);
        v.PaintAll([luff, root, tip, hubPart, ring, genset, bunker, chute, battery], "frame", paint);
        v.Paint(run, "#d02a1e");
        _ = wheel;
    }
}
