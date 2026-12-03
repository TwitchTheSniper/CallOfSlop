using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// A mine shaft's Skip (terrain brief K5, Sean 2026-12-02; design page "Shaft"): a tall steel box hung by a bail from a Hoist Drum's rope,
/// open at the top to be filled from a chute or a hopper at the shaft's foot, a door in its floor. Wound up to the headframe's sheave it tips
/// into the bin or hopper beside its door (ConstructShaft.cs). It is a door scoop (its floor's door, as the Dipper's back) whose edge is its
/// top lip, so it never bites the ground it stands on. Written by ShaftParts into Constructs/Parts/Shaft; the Bucket die's "skip" pattern
/// presses it at any width (PressParts.Buckets.cs).
/// </summary>
public sealed partial class ScoopParts
{
    /// <summary>The Skip: 1.5 m square, 2.5 m tall, its bail and eye over the top.</summary>
    internal static Part Skip()
    {
        var c = Small;
        const int n = 6;
        var w = n * c.Cell;
        double z0 = c.Lo(), z1 = c.Hi(n), y0 = c.Lo(), y1 = c.Hi(10);
        double lng = z1 - z0, high = y1 - y0, xl = -w / 2, xh = w / 2, t = 0.06, mz = (z0 + z1) / 2;
        var p = new Part("Skip", c, "Rigs", "A mine shaft's skip: hang it by its eye from a Hoist Drum's rope over the headframe's sheave, beside Shaft Guides so it doesn't swing. Fill it at the foot from a chute or a hopper; wound up to the sheave it tips into the bin or hopper beside its door. Wire its Trip high and its door opens anywhere.",
            role: "storage", material: "steel", color: Shell, group: "Gathering");
        p.Add(Box([xl, y0, z0], [xh, y0 + t, z1])); // the floor (the door's frame)
        foreach (var (a, b) in new[] { (xl, xl + t), (xh - t, xh) })
            p.Add(Box([a, y0 + t, z0], [b, y1, z1])); // the sides
        p.Add(Box([xl + t, y0 + t, z0], [xh - t, y1, z0 + t])); // the back
        p.Add(Box([xl + t, y0 + t, z1 - t], [xh - t, y1, z1])); // the front
        // Hoops round it, and a wear band at its lip.
        foreach (var y in new[] { y0 + high * 0.3, y0 + high * 0.65 })
        {
            p.Add(Box([xl - 0.03, y, z0 - 0.03], [xh + 0.03, y + 0.08, z0], Bar, detail: true));
            p.Add(Box([xl - 0.03, y, z1], [xh + 0.03, y + 0.08, z1 + 0.03], Bar, detail: true));
            p.Add(Box([xl - 0.03, y + 0.004, z0 + 0.004], [xl, y + 0.076, z1 - 0.004], Bar, detail: true));
            p.Add(Box([xh, y + 0.004, z0 + 0.004], [xh + 0.03, y + 0.076, z1 - 0.004], Bar, detail: true));
        }
        p.Add(Box([xl + t, y1 - 0.12, z0 + t], [xh - t, y1 - 0.004, z0 + t + 0.03], Wear, detail: true)); // the lip's wear plates
        p.Add(Box([xl + t, y1 - 0.12, z1 - t - 0.03], [xh - t, y1 - 0.004, z1 - t], Wear, detail: true));
        // The floor's door: a plate under the floor on a hinge across one side, swinging down while it tips.
        var pivot = Py.L(R(xl + 0.1), R(y0), 0);
        PyDict DoorBox(double[] mn, double[] mx, string colour) =>
            Box(mn, mx, colour, detail: true)!.Update(("work", "hinge"), ("pivot", pivot), ("axis", "+z"), ("travel", 70));
        p.Add(DoorBox([xl + 0.1, y0 - 0.05, z0 + 0.1], [xh - 0.1, y0 - 0.006, z1 - 0.1], Wear));
        p.Add(DoorBox([xh - 0.3, y0 - 0.09, mz - 0.08], [xh - 0.14, y0 - 0.05, mz + 0.08], Hazard)); // its latch
        // The bail: two legs up the sides and a bar over, the rope's eye on it; the guide shoes on its back corners.
        foreach (var x in new[] { xl + 0.02, xh - 0.1 })
            p.Add(Box([x, y1 - 0.5, mz - 0.06], [x + 0.08, y1 + 0.45, mz + 0.06], Bar));
        p.Add(Box([xl + 0.02, y1 + 0.37, mz - 0.07], [xh - 0.02, y1 + 0.47, mz + 0.07], Bar));
        p.Add(PinX(-0.1, 0.1, y1 + 0.56, mz, 0.07, Pin)); // the eye
        p.Add(Box([-0.12, y1 + 0.466, mz - 0.05], [0.12, y1 + 0.5, mz + 0.05], Tooth, detail: true)); // its saddle
        foreach (var x in new[] { xl - 0.08, xh })
            foreach (var y in new[] { y0 + 0.2, y1 - 0.3 })
                p.Add(Box([x, y, z0 - 0.08], [x + 0.08, y + 0.2, z0 + 0.12], Tooth, detail: true)); // the guide shoes
        p.Add(Box([xl + 0.2, y1 - 0.35, z1 + 0.004], [xh - 0.2, y1 - 0.25, z1 + 0.016], Hazard, detail: true)); // a painted band
        p.Sock("under", [0, y0, mz], "-y");
        p.Sock("back", [0, y0 + high / 2, z0], "-z");
        p.Sock("bail", [0, y1 + 0.47, mz], "+y");
        var area = 2 * w * lng + 2 * w * high + 2 * lng * high;
        var mass = MassOf(c, area, t) + 30; // (and the bail)
        Store(p, [xl + t + 0.005, y0 + t + 0.005, z0 + t + 0.005], [xh - t - 0.005, y1 - 0.15, z1 - t - 0.005], xl, xh, y1 - 0.01, z1 - 0.01, [xl, y1, z0], [xh, y1, z0],
            [0, 1, 0], 0.2, ForceOf(400, w, mass), 0.3, 1, 150, 4.0, ("door", Vec(0, y0 + 0.03, mz)));
        p.Set(("rig", Kw(("kind", "skip"), ("eye", Vec(0, y1 + 0.42, mz)))), ("collider", "boxes")); // (the eye's point within the bail's bar: a part's points stay inside its solid bounds)
        p.Stats(mass, area * c.HealthM2 * 1.5, c.Armour);
        return p;
    }
}
