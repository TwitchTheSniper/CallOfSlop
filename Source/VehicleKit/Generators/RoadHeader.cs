using System.Numerics;

namespace CallOfSlop.VehicleKit.Generators;

/// <summary>
/// The road header, a tunnelling machine (underground mining, terrain brief K3, Sean 2026-12-02; design page "The tunnelling head";
/// docs/sandbox/constructs/gathering-and-salvage.md "Road headers"): the Excavator's tracked undercarriage and slewing house, with a boom
/// on a pressed motor hinge carrying a Cutter Drum at its tip, a Gathering Apron at the undercarriage's nose and a bulk belt from the
/// apron's Out back over the machine to a Ring Chute at its tail, which drops the spoil into a hauler backed under it (or heaps it there).
/// The boom is a short post on the hinge's leaf with the arm forward from its top, built level. From the seat: the tracks drive it; Q and E
/// slew the house, sweeping the drum across the face; the lever right of the seat (middle: level) luffs the boom from 40 degrees up (a 6 m roof) to 35
/// down (the floor ahead of the apron); the switch beside it runs the drum. A road header is these pieces on a carrier: nothing here is a rig generator (the K briefs' rule), only the shipped machine.
/// </summary>
public sealed class RoadHeader(FactionStyle style) : VehicleShape(style)
{
    public override string Shape => "Road Header";
    public override IReadOnlyList<int> Seeds => [1];

    public override VehicleCheckOptions? Checks => new() { SkidSteers = true, MaxParts = 300, MaxMass = 24000, MinDistance = 6, MinTurn = 20, MinStability = 0.5f, MaxYawDrift = 25 };

    /// <summary>The boom's lever runs it from <see cref="BoomUp"/> degrees over level (the drum at a 6 m roof) to <see cref="BoomDown"/> under it (the drum on the floor ahead of the apron).</summary>
    public const float BoomUp = -40, BoomDown = 35;

    /// <summary>The boom's beams, hinge to drum (m).</summary>
    public const float BoomLong = 4f;

    public override void Build(Vehicle v)
    {
        v.Description = "A road header: a tunnelling machine on tracks. A Cutter Drum on a boom cuts the face, a Gathering Apron at its nose takes what falls and a belt carries it back over the machine to the tail chute, which drops it into a hauler backed under it. "
                        + "Drive it from the seat; Q and E slew the boom across the face; the lever right of the seat luffs it (from the roof down to the floor); the switch beside it runs the drum. "
                        + "Sweep the drum over the face a row at a time, floor first, then drive on into the cut.";
        var d = v.Dice.Fork("shape");
        v.Heavy();

        // ---- The undercarriage: the Excavator's (rails, a Wide Differential at the back and a Track each side, reaching forward).
        v.Ladder(-1.675f, 3.5f, 1.125f, 0.75f, "Wide Differential"); // (the nose rails 0.5 m longer than the Excavator's: the apron clears the tracks' front)
        foreach (var side in new[] { "-x", "+x" })
        {
            var spring = v.Onto(v.Diff!, side, "Stiff Suspension", "mount");
            VPart? track = null;
            for (var spin = 0; spin < 4 && track == null; spin++)
                if (v.TurnOf(spring, "axle", "Track", "axle", spin) is { } turn && Rot24.Apply(turn, Vector3.UnitZ).Z > 0.9f)
                    track = v.Onto(spring, "axle", "Track", "axle", spin);
            v.Wheels.Add(track ?? throw new VehicleKitException("no turn of the Track reaches forward from the differential"));
        }
        var trackMid = v.RearAxleZ - 2.15f;
        v.Powertrain(v.RailZ(v.RearAxleZ - 1.5f), "V8 Engine", "Automatic Gearbox");
        v.Onto(v.Engine!, "+x", "Alternator", "-x", 0);
        var tailSill = v.Sill(v.RailZ(v.RearAxleZ + 0.5f)); // (it carries the spoil chute; the engine drinks from the house's tank)

        // ---- The apron on the nose rails: its back welded to their front ends, its lip forward (-z) on the floor under the face.
        var apron = v.Onto(v.NoseL[^1], "-z", RoadHeaderPartsNames.Apron, "+z", 0);

        // ---- The house: a turntable on a three-layer sill, a spine, a cross beam at its front, as the Excavator's.
        var houseZ = v.RailZ(trackMid - 0.5f);
        var pedestal = v.Sill(houseZ, 0.5f, 3);
        var table = v.Put("Turntable 3x3 Medium", new Vector3(0, Vehicle.SillTop(3) + 0.15f, houseZ), Orient.Upright, 0.2f, pedestal, "base");
        var top = v.SocketPoint(table, "top").Y;
        var spine = v.Put("Square Beam 2 m", new Vector3(0, top + Vehicle.Half, houseZ - 0.375f), Orient.Along(Vector3.UnitZ), 0.2f, table);
        var front = v.SocketPoint(spine, "-z").Z;
        var rear = v.SocketPoint(spine, "+z").Z;
        var cross = v.Put("Square Beam 2 m", new Vector3(0, top + Vehicle.Half, front - Vehicle.Half), Orient.Along(Vector3.UnitX), 0.2f, spine);
        var deckY = top + 2 * Vehicle.Half;

        // ---- The boom: the Excavator's pressed motor hinge on the cross beam's right, its leaf up, BoomLong of beams standing on it, the drum on top.
        const float boomX = 0.75f;
        var boomHinge = v.Put(Excavator.BigHinge, new Vector3(boomX, deckY + 0.375f, front - Vehicle.Half), new Orient(Vector3.UnitX, Vector3.UnitY, Vector3.UnitY, -Vector3.UnitX), 0.2f, cross, "base"); // (its axis to the left: a positive angle lays the boom forward)
        var boomBase = v.SocketPoint(boomHinge, "leaf");
        var stub = Run(v, boomHinge, boomBase, Vector3.UnitY, 0.5f); // (a short post on the leaf, the boom forward from its top)
        var boom = Run(v, stub[^1], new Vector3(boomX, boomBase.Y + 0.5f - Vehicle.Half, boomBase.Z - Vehicle.Half), -Vector3.UnitZ, BoomLong);
        boom.InsertRange(0, stub);
        var drum = v.Onto(boom[^1], "+z", RoadHeaderPartsNames.Drum, "base", 0); // (a beam laid along -z has its own +z at its tip)

        // ---- The cab: a seat on a sill across the spine left of the boom, a Driving Module behind, the luff lever and the drum's switch.
        var seatZ = front + 1.125f;
        var seatSill = v.Put("Square Beam 2 m", new Vector3(-0.125f, deckY + Vehicle.Half, seatZ), Orient.Along(Vector3.UnitX), 0.2f, spine);
        var seat = v.Stand("Seat", new Vector3(-0.75f, deckY + 2 * Vehicle.Half, seatZ), Orient.Forward, seatSill, "bottom", 0.2f);
        v.Seats.Add(seat);
        var module = v.Onto(seat, "back", "Driving Module", "-z", 0);
        v.Wire(seat, module);
        v.Wire(module, v.Engine!);
        v.Link("data", module, table, "roll", null); // (Q and E slew the house, sweeping the drum across the face)
        var lever = v.Stand("Analog Lever", new Vector3(-0.25f, deckY + 2 * Vehicle.Half, seatZ), Orient.Forward, seatSill, "-y");
        v.Config(lever, ("low", -1.0), ("high", 1.0), ("value", 0.0));
        v.Config(boomHinge, ("min", (double)BoomUp), ("max", (double)BoomDown));
        v.Wire(lever, boomHinge);
        var run = v.Stand("Switch", new Vector3(0f, deckY + 2 * Vehicle.Half, seatZ), Orient.Forward, seatSill, "-y");
        v.Wire(run, drum);

        // ---- Power: the drum draws ~90 kW while it cuts, the slew and luff motors tens of kW: a Small Genset (100 kW) and a battery at the house's back,
        // its counterweight against the boom out front, and a ballast slab behind.
        var genset = v.Onto(spine, "+z", "Small Genset", "-z", 0);
        var houseTank = v.Onto(genset, "+y", "Fuel Tank", "-y", 0);
        v.Link("pipe", houseTank, genset, null, "Fuel in", laid: true);
        v.FuelFrom(houseTank);
        var battery = v.Onto(genset, "-x", "Battery", "+x", 0);
        var ballast = v.Onto(genset, "+z", "Small Ballast Slab", "-z", 0);

        // ---- The tail chute on the tail sill's back, its lip over the back, and the belt from the apron's Out to its In.
        var adapter = v.Onto(tailSill, "+x1", "Adapter Medium to Small", "front2.2", 0); // (the chute is a medium part: an adapter plate face down on the sill)
        var chute = v.Onto(adapter, "back", "Ring Chute", "-y", 2); // (its lip back, over the tail)
        v.Link("belt", apron, chute, "Out", "In", null, false, new Vector2(0.8f, 0));

        v.Deck("house", deckY, new Vehicle.Rect(-1.125f, 1.125f, front - Vehicle.Half, rear - 0.25f), "deck",
            [new Vehicle.Rect(boomX - 0.5f, boomX + 0.5f, front - 0.75f, front + 0.25f), new Vehicle.Rect(-1.125f, 1.125f, seatZ - 0.25f, seatZ + 0.75f)]);
        try
        {
            v.Paint(v.Onto(boom[^1], "-x6", "Lamp", "-y", null, clear: true), "#e8d890"); // (a work lamp on the boom, lighting the face: underground is dark)
        }
        catch (VehicleKitException)
        {
            // (no room there: none)
        }

        var paint = d.Fork("paint");
        v.PaintAll([.. boom, .. v.Panels["house"]], "body", paint);
        v.PaintAll([boomHinge, table, spine, cross, seatSill], "frame", paint);
        v.PaintAll([battery, genset, ballast], "frame", paint);
        v.PaintAll([houseTank], "body", paint);
    }

    /// <summary>Square beams end to end from <paramref name="from"/> along <paramref name="dir"/>, <paramref name="length"/> metres (2 m, then 1, 0.75, 0.5 m).</summary>
    private static List<VPart> Run(Vehicle v, VPart on, Vector3 from, Vector3 dir, float length)
    {
        var list = new List<VPart>();
        var left = length;
        var at = from;
        var last = on;
        while (left > 0.01f)
        {
            var m = left >= 2 ? 2f : left >= 1 ? 1f : left >= 0.75f ? 0.75f : 0.5f;
            if (left < 0.49f)
                throw new VehicleKitException($"a beam run of {length} m can't be made of 2, 1, 0.75 and 0.5 m beams");
            var name = m switch { 2f => "Square Beam 2 m", 1f => "Square Beam 1 m", 0.75f => "Square Beam 0.75 m", _ => "Square Beam 0.5 m" };
            last = v.Put(name, at + dir * (m * 0.5f), Orient.Along(dir), 0.05f, last);
            list.Add(last);
            at += dir * m;
            left -= m;
        }
        return list;
    }

    /// <summary>The spin that turns <paramref name="part"/>'s own <paramref name="own"/> to <paramref name="want"/> on <paramref name="on"/>'s socket.</summary>
    private static int SpinFor(Vehicle v, VPart on, string socket, string part, string by, Vector3 own, Vector3 want)
    {
        for (var spin = 0; spin < 4; spin++)
            if (v.TurnOf(on, socket, part, by, spin) is { } turn && Vector3.Dot(Rot24.Apply(turn, own), want) > 0.9f)
                return spin;
        throw new VehicleKitException($"no spin of the {part} on the {on.Name}'s {socket} turns it that way");
    }
}

/// <summary>The road header's part names (RoadHeaderParts.cs; the game can't reference the part kit's generator classes from here).</summary>
internal static class RoadHeaderPartsNames
{
    public const string Drum = "Cutter Drum", Apron = "Gathering Apron";
}
