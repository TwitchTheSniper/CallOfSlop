using System.Numerics;

namespace CallOfSlop.VehicleKit.Generators;

/// <summary>
/// The trencher, a digging rig (terrain brief N; docs/sandbox/constructs/gathering-and-salvage.md "Trenchers"): the Excavator's tracked undercarriage with
/// the cab at the nose, a Small Genset amidships for the cutter's power and, on a motor hinge on the tail sill, a Trencher Sprocket, Boom, Cutter Chain,
/// Nose Idler, Crumber Shoe and Spoil Auger. Built in its travelling pose, the boom level out behind; its lever swings the boom nose down to
/// <see cref="BoomDown"/> degrees, where the chain reaches about 1.5 m under the ground. Drive it slowly forward with the chain running and it cuts a trench
/// behind it, the auger throwing the spoil off to the left.
/// </summary>
public sealed class Trencher(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Trencher";
    public override IReadOnlyList<int> Seeds => [1];

    /// <summary>How far the boom's lever swings it nose down from level.</summary>
    public const float BoomDown = 75;

    public override VehicleCheckOptions? Checks => new() { SkidSteers = true, MaxParts = 300, MaxMass = 16000, MinDistance = 8, MinTurn = 30, MinStability = 0.5f, MaxYawDrift = 20 };

    public override void Build(Vehicle v)
    {
        v.Description = "A chain trencher on tracks: drive it from the seat. The lever right of the seat swings the trencher boom down behind it (lever forward: down), "
                        + "the switch beside it runs the cutter chain. Lower the boom with the chain running and drive slowly forward: it cuts a trench behind you, "
                        + "and the auger throws the spoil off to the left.";
        var d = v.Dice.Fork("shape");
        v.Heavy();

        // ---- The undercarriage: the Excavator's (rails, a Wide Differential at the back, a Track on a Stiff Suspension each side reaching forward).
        v.Ladder(-1.675f, 4f, 0.625f, 1f, "Wide Differential");
        foreach (var side in new[] { "-x", "+x" })
        {
            var spring = v.Onto(v.Diff!, side, "Stiff Suspension", "mount");
            VPart? track = null;
            for (var spin = 0; spin < 4 && track == null; spin++)
                if (v.TurnOf(spring, "axle", "Track", "axle", spin) is { } turn && Rot24.Apply(turn, Vector3.UnitZ).Z > 0.9f)
                    track = v.Onto(spring, "axle", "Track", "axle", spin);
            v.Wheels.Add(track ?? throw new VehicleKitException("no turn of the Track reaches forward from the differential"));
        }
        v.Powertrain(v.RailZ(v.RearAxleZ - 1.5f), "V8 Engine", "Automatic Gearbox");
        v.Onto(v.Engine!, "+x", "Alternator", "-x", 0);

        // ---- The cab at the nose: a seat on a sill, a Driving Module behind it, the boom's lever and the chain's switch on the sill's right.
        var seatZ = v.RailZ(v.FrontAxleZ + 0.5f);
        var seatSill = v.Sill(seatZ);
        var seat = v.Stand("Seat", new Vector3(-0.125f, Vehicle.SillTop(1), seatZ), Orient.Forward, seatSill, "bottom", 0.2f);
        v.Seats.Add(seat);
        var module = v.Onto(seat, "back", "Driving Module", "-z", 0);
        v.Wire(seat, module);
        v.Wire(module, v.Engine!);
        var lever = v.Stand("Analog Lever", new Vector3(0.25f, Vehicle.SillTop(1), seatZ), Orient.Forward, seatSill, "-y");
        v.Config(lever, ("low", 0.0), ("high", 1.0), ("value", 0.0));
        
        // ---- The power pack amidships: a Small Genset (100 kW) for the chain's 15 kW, a battery on its side, a fuel tank on its top feeding it and the engine.
        var packZ = v.RailZ(seatZ + 1.0f);
        var packSill = v.Sill(packZ);
        var genset = v.Stand("Small Genset", new Vector3(0, Vehicle.SillTop(1), packZ), Orient.Forward, packSill, "-y");
        var tank = v.Onto(genset, "+y", "Fuel Tank", "-y", 0);
        v.Link("pipe", tank, genset, null, "Fuel in", laid: true);
        v.FuelFrom(tank);
        var battery = v.Onto(genset, "-x", "Battery", "+x", 0);
        var run = v.Onto(genset, "+x", "Switch", "-x", 0); // (the chain's RUN switch, on the pack's right side, in reach of the seat)

        // ---- The trencher on the tail: a Motor Hinge 3x3 Medium standing on the tail sill, its leaf up and its axis across (a positive angle lays the boom's nose down),
        // the Trencher Sprocket on its leaf by its underside, the boom out behind it, the chain on the boom's top, the idler at its nose.
        var tailZ = v.RailZ(v.RearAxleZ + 0.75f);
        var tailSill = v.Sill(tailZ, 0.5f);
        var hinge = v.Put("Motor Hinge 3x3 Medium", new Vector3(0.75f, Vehicle.SillTop(1) + 0.375f, tailZ), new Orient(Vector3.UnitX, Vector3.UnitY, Vector3.UnitY, Vector3.UnitX), 0.2f, null, "base");
        var leaf = v.SocketPoint(hinge, "leaf");
        var arm = v.Put("Square Beam 0.75 m", new Vector3(leaf.X - 0.25f, leaf.Y + 0.125f, leaf.Z), Orient.Along(Vector3.UnitX), 0.2f, hinge); // (an arm across from the leaf to the boom's side: the hinge stands clear of the chain's loop)
        var boom = v.Onto(arm, "-z", "Trencher Boom", "+x.0", SpinFor(v, arm, "-z", "Trencher Boom", "+x.0", Vector3.UnitZ, Vector3.UnitZ));
        var sprocket = v.Onto(boom, "-z", "Trencher Sprocket", "+z", SpinFor(v, boom, "-z", "Trencher Sprocket", "+z", Vector3.UnitY, Vector3.UnitY));
        var chain = v.Onto(boom, "+y", "Cutter Chain", "-y", SpinFor(v, boom, "+y", "Cutter Chain", "-y", Vector3.UnitZ, Vector3.UnitZ));
        var idler = v.Onto(boom, "+z", "Nose Idler", "-z", SpinFor(v, boom, "+z", "Nose Idler", "-z", Vector3.UnitY, Vector3.UnitY));
        var auger = v.Onto(boom, "-x.0", "Spoil Auger", "+x", SpinFor(v, boom, "-x.0", "Spoil Auger", "+x", Vector3.UnitY, Vector3.UnitY)); // (its spout out to the left: the spoil lands beside the trench)
        v.Config(hinge, ("min", 0.0), ("max", (double)BoomDown));
        v.Wire(lever, hinge);
        v.Wire(run, chain);

        // ---- Dress: a work lamp over the boom's root, the cab's shell by seed.
        var shell = d.Fork("cab").Pick((string[])["Roll Cage", "Tin Roof Cab", "Mesh Guard Cage"]);
        try
        {
            v.Panels["cabshell"] = [v.Stand(shell, new Vector3(-0.125f, Vehicle.SillTop(1), seatZ + 0.5f), Orient.Forward, packSill, "footL", 0.3f)];
        }
        catch (VehicleKitException)
        {
            v.Panels["cabshell"] = []; // (no shell fits over this seat: an open cab)
        }

        // ---- Paint.
        var paint = d.Fork("paint");
        v.PaintAll([boom, idler], "body", paint);
        v.PaintAll([hinge, arm, sprocket, chain, auger, seatSill, packSill, tailSill], "frame", paint);
        v.PaintAll([genset, battery], "frame", paint);
        v.PaintAll([tank], "body", paint);
        v.PaintAll(v.Panels["cabshell"], "body", paint);
        v.Paint(run, "#d02a1e");
    }

    /// <summary>The spin that turns <paramref name="part"/>'s own <paramref name="own"/> to <paramref name="want"/> on <paramref name="on"/>'s socket.</summary>
    internal static int SpinFor(Vehicle v, VPart on, string socket, string part, string by, Vector3 own, Vector3 want)
    {
        for (var spin = 0; spin < 4; spin++)
            if (v.TurnOf(on, socket, part, by, spin) is { } turn && Vector3.Dot(Rot24.Apply(turn, own), want) > 0.9f)
                return spin;
        var why = new List<string>();
        for (var spin = 0; spin < 4; spin++)
            try
            {
                var t = v.TurnOf(on, socket, part, by, spin);
                why.Add(t is { } tt ? $"{spin}: {Rot24.Apply(tt, own)}" : $"{spin}: refused");
            }
            catch (Exception e)
            {
                why.Add(e.Message);
            }
        throw new VehicleKitException($"no spin of the {part} on the {on.Name}'s {socket} turns it that way ({string.Join("; ", why)})");
    }
}
