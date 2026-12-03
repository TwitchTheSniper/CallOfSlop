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

        var r = MediumRig.Build(v, Boom, LuffUp, LuffDown);
        // ---- The wheel: an adapter on the boom's tip, the Bucket Wheel Hub on it and the wheel on the hub's left side.
        var tip = v.Onto(r.Boom, "+z", "Adapter Medium to Small", "front2.2", 0);
        var hubPart = v.Onto(tip, "back", "Bucket Wheel Hub", "+z", Trencher.SpinFor(v, tip, "back", "Bucket Wheel Hub", "+z", Vector3.UnitX, Vector3.UnitX));
        var wheel = v.Onto(hubPart, "-x", "Bucket Wheel", "+x", 0);
        // ---- The discharge: a Ring Chute on the counter girder's end, over the hauler's bay.
        var chute = v.Onto(r.Tail, "+y.0.3", "Ring Chute", "-y", Trencher.SpinFor(v, r.Tail, "+y.0.3", "Ring Chute", "-y", Vector3.UnitZ, Vector3.UnitZ));
        var (deck, luff) = (r.Deck, r.Luff);
        var run = v.Onto(deck, "front4.3", "Switch", "-y", 0);
        v.Wire(run, wheel);

        // ---- Paint.
        var paint = d.Fork("paint");
        r.Paint(v, paint);
        v.PaintAll([tip, hubPart, chute], "frame", paint);
        v.Paint(run, "#d02a1e");
    }
}

/// <summary>
/// The medium rigs' shared machine (the Wheel Excavator and the Stacker, terrain brief N): a cross girder on two Medium Bogies, each on a Medium Hub Motor
/// (skid steered from the seat: its Driving Module is wired to both); a Turret Ring pressed 3.2 m across between size adapters, slewed by Q and E; a riser and the
/// house girder on it; a Motor Hinge Medium on the house's front end luffing a pressed Box Boom (an adapter at its root: a pressed piece has small sockets);
/// a counter girder behind the house with the Medium Genset (12 t, the counterweight, and the circuit's 1 MW) and its bunker on it; and the cab on the house's top
/// (a seat, the Driving Module, a battery) with the luff's Analog Lever at deck socket front4.1, which starts with the boom level or (<c>startUp</c>) right up.
/// </summary>
internal sealed class MediumRig
{
    public VPart Cross = null!, Ring = null!, Riser = null!, House = null!, Luff = null!, Root = null!, Boom = null!, Tail = null!, Genset = null!, Bunker = null!, Deck = null!, Seat = null!, Module = null!, Battery = null!, Lever = null!;
    public List<VPart> Hubs = new();

    public static MediumRig Build(Vehicle v, string boom, float luffUp, float luffDown, bool startUp = false)
    {
        var r = new MediumRig();
        // ---- The undercarriage: a cross girder at the tracks' axle height, a Medium Hub Motor on each end and a Medium Bogie on each.
        r.Cross = v.Root("Medium Girder 3 m", new Vector3(0, 1.5f, 0), new Orient(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, Vector3.UnitY));
        foreach (var end in new[] { "-z", "+z" })
        {
            var hub = v.Onto(r.Cross, end, "Medium Hub Motor", "mount", Trencher.SpinFor(v, r.Cross, end, "Medium Hub Motor", "mount", Vector3.UnitY, Vector3.UnitY));
            v.Wheels.Add(v.Onto(hub, "axle", "Medium Bogie", "axle", Trencher.SpinFor(v, hub, "axle", "Medium Bogie", "axle", Vector3.UnitZ, Vector3.UnitZ)));
            r.Hubs.Add(hub);
        }
        // ---- The slew: an adapter on the girder's middle, the Turret Ring on it, an adapter turned over on the ring's top, a riser and the house girder.
        var under = v.Onto(r.Cross, "+y.0.1", "Adapter Medium to Small", "back", 0);
        r.Ring = v.Onto(under, "front2.2", WheelExcavator.Ring, "base", 0);
        var over = v.Onto(r.Ring, "top", "Adapter Medium to Small", "front2.2", 0);
        r.Riser = v.Onto(over, "back", "Medium Column 1 m", "-y", 0); // (a metre up: a wheel's lips clear the ground with the boom level)
        r.House = v.Onto(r.Riser, "+y", "Medium Girder 3 m", "-y.0.1", Trencher.SpinFor(v, r.Riser, "+y", "Medium Girder 3 m", "-y.0.1", Vector3.UnitZ, Vector3.UnitZ));
        // ---- The boom: a Motor Hinge Medium on the house's front end, its leaf forward and its axis to the left (a positive angle lowers the boom).
        r.Luff = v.Onto(r.House, "-z", "Motor Hinge Medium", "base", Trencher.SpinFor(v, r.House, "-z", "Motor Hinge Medium", "base", Vector3.UnitY, -Vector3.UnitX));
        r.Root = v.Onto(r.Luff, "leaf", "Adapter Medium to Small", "back", 0);
        r.Boom = v.Onto(r.Root, "front2.2", boom, "-z", Trencher.SpinFor(v, r.Root, "front2.2", boom, "-z", Vector3.UnitY, Vector3.UnitY));
        v.Config(r.Luff, ("min", -(double)luffUp), ("max", (double)luffDown));
        // ---- The counter girder behind the house: the genset (the counterweight) and its bunker.
        r.Tail = v.Onto(r.House, "+z", "Medium Girder 4 m", "-z", Trencher.SpinFor(v, r.House, "+z", "Medium Girder 4 m", "-z", Vector3.UnitY, Vector3.UnitY));
        r.Genset = v.Onto(r.Tail, "+y.0.0", "Medium Genset", "-y", 0);
        r.Bunker = v.Onto(r.Genset, "+y", "Medium Fuel Bunker", "-y", 0);
        v.Link("pipe", r.Bunker, r.Genset, null, "Fuel in", laid: true);
        // ---- The cab on the house's top: a seat on an adapter, the Driving Module beside it (wired to both hub motors and the ring), a battery, the luff lever.
        r.Deck = v.Onto(r.House, "+y.0.0", "Adapter Medium to Small", "back", 0);
        r.Seat = v.Onto(r.Deck, "front2.2", "Seat", "bottom", Trencher.SpinFor(v, r.Deck, "front2.2", "Seat", "bottom", -Vector3.UnitZ, -Vector3.UnitZ));
        v.Seats.Add(r.Seat);
        r.Module = v.Onto(r.Deck, "front0.2", "Driving Module", "-y", 0);
        v.Wire(r.Seat, r.Module);
        foreach (var hub in r.Hubs)
            v.Wire(r.Module, hub);
        v.Link("data", r.Module, r.Ring, "roll", null);
        r.Battery = v.Onto(r.Deck, "front0.4", "Battery", "-y", 0);
        r.Lever = v.Onto(r.Deck, "front4.1", "Analog Lever", "-y", 0);
        v.Config(r.Lever, ("low", -1.0), ("high", 1.0), ("value", startUp ? 0.0 : Math.Round(luffUp / (luffUp + luffDown), 3))); // (where it starts: the boom level, as built, or right up: a stacker travels with its head high)
        v.Wire(r.Lever, r.Luff);
        return r;
    }

    public void Paint(Vehicle v, Dice paint)
    {
        v.PaintAll([Boom, House, Tail, Cross, Riser], "body", paint);
        v.PaintAll([Luff, Root, Ring, Genset, Bunker, Battery], "frame", paint);
    }
}
