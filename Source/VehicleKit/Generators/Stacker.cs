using System.Numerics;

namespace CallOfSlop.VehicleKit.Generators;

/// <summary>
/// The stacker, a digging rig's yard machine (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Stockpiles"): the Wheel Excavator's medium
/// machine (<see cref="MediumRig"/>) with a long pressed Box Boom and a Stacker Head under its tip, fed by a Surge Hopper hung beside the counter girder and a
/// bulk belt from the hopper along the boom to the head. Tip or pour into the hopper (the Wheel Excavator's Ring Chute reaches it, so does an excavator's bucket),
/// drive the head over a Stockpile Pad, and the pile grows under it; Q and E slew the boom across the pad, the lever luffs it up as the pile rises.
/// </summary>
public sealed class Stacker(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Stacker";
    public override IReadOnlyList<int> Seeds => [1];

    /// <summary>The boom: the Box Boom pressed 8 m long, its idler sets the belt's look along its top.</summary>
    public const string Boom = "Pressed Part (beam.boxboom hollow 120x150x800 steel)";

    /// <summary>The luff's range, degrees from level: up as a pile rises, a little down to reach a low pad.</summary>
    public const float LuffUp = 20, LuffDown = 10;

    public override VehicleCheckOptions? Checks => new() { SkidSteers = true, HubMotors = true, MaxParts = 300, MaxMass = 120000, MinDistance = 4, MinTurn = 10, MinStability = 0.3f, MaxYawDrift = 30 };

    public override void Build(Vehicle v)
    {
        v.Description = "A stacker: drive it from the seat (A and D turn it on its tracks), Q and E slew the boom, the lever luffs it (back: up). "
                        + "Pour ore into the hopper beside its tail (a wheel excavator's chute reaches it); the belt carries it along the boom to the Stacker Head, "
                        + "which drops it onto a Stockpile Pad under its nose.";
        var d = v.Dice.Fork("shape");
        var r = MediumRig.Build(v, Boom, LuffUp, LuffDown, startUp: true);
        // ---- The head: under the boom's tip, its nose forward.
        var head = v.Onto(r.Boom, "-y.2", "Stacker Head", "+y.2.2", Trencher.SpinFor(v, r.Boom, "-y.2", "Stacker Head", "+y.2.2", Vector3.UnitZ, -Vector3.UnitZ));
        // ---- The hopper: on an adapter on the counter girder's right side, hung by its top's side sockets.
        var side = v.Onto(r.Tail, "+x.0.3", "Adapter Medium to Small", "back", 0);
        var hopper = v.Onto(side, "front2.2", "Surge Hopper", "+x.9.0", Trencher.SpinFor(v, side, "front2.2", "Surge Hopper", "+x.9.0", Vector3.UnitZ, -Vector3.UnitZ)); // (its feeder forward)
        // ---- The belt from the hopper's feeder to the head's Chute in, along under the boom.
        var outAt = v.CentreOf(hopper) + new Vector3(0, -0.93f, -1f);
        var inAt = v.CentreOf(head) + new Vector3(0, 0.05f, 1f);
        v.Link("belt", hopper, head, "Chute out", "Chute in", laid: true, nodes: [outAt with { Z = outAt.Z - 1.5f, Y = outAt.Y + 0.1f }, inAt with { X = outAt.X, Z = -1f }, inAt with { Z = inAt.Z + 1.5f }]);

        // ---- Paint.
        var paint = d.Fork("paint");
        r.Paint(v, paint);
        v.PaintAll([head, side, hopper], "frame", paint);
    }
}
