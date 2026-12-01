using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The works' power (Sean, 2026-12-01: "The generator sets now collide with the new press lines. Move the generator sets and look into building
/// a single large generator instead of having these smaller high-pitched ones all over the place"). Until then four Engine Kit sets (small
/// pieces at high revs, each its own body on a heavy power cable) stood where his layout drew them, at layout z 52, x -34, -24, 24 and 34,
/// and the wide press cell's Extruder and the missile cell's station (ZeroDayWorks2.MissileWorks.cs) were laid over two of them. One Works
/// Generator (WorksGeneratorParts: a slow V16 and its alternator, 3 MW, the four sets' 2.85 MW and a little over) now stands at the back of the
/// works, on the free floor between the two refinery rows (layout x -13 to 13, z -88 to -142; "generator at back", Sean's line plan), welded to
/// the floor, so it feeds the works' own circuit with no cable: its radiator to the back, its alternator toward the works. Two Medium Fluid
/// Bunkers of fuel (full when spawned) are piped to its Fuel in from the west, and four Ship Battery Banks to the east carry the circuit while
/// it comes up (its spool, 8 s). The layout's four "Kit Genset" items are dropped (<see cref="IsKitGenset"/>); nothing else moves.
/// </summary>
public sealed partial class ZeroDayWorks2
{
    public const string Generator = WorksGeneratorParts.PartName;

    /// <summary>The generator's middle (site: x, z; layout z is the negative of site z) and its fuel and batteries beside it.</summary>
    private static readonly Vector2 GenAt = new(0, 124);

    private static readonly Vector2[] GenBunkers = [new(-8, 120), new(-8, 127)];

    private static readonly Vector2[] GenBatteries = [new(7, 118), new(7, 121.5f), new(7, 125), new(7, 128.5f)];

    /// <summary>A layout item for one of the four old Engine Kit sets (replaced by the Works Generator).</summary>
    private static bool IsKitGenset(System.Text.Json.JsonElement e) =>
        e.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String && n.GetString()!.StartsWith("Kit Genset", StringComparison.Ordinal);

    private sealed partial class Script
    {
        /// <summary>The Works Generator at the back, its two fuel bunkers piped to it and its battery banks (see the class summary).</summary>
        private void LayPower()
        {
            var gen = Piece(Generator, GenAt, Up, WorksGeneratorParts.BodyColour); // (its own engine green, not the power paint)
            if (gen == null)
            {
                Note($"power: no {Generator} at ({GenAt.X}, {GenAt.Y}): the works has no power plant");
                return;
            }
            var bunkers = new List<VPart>();
            foreach (var at in GenBunkers)
                if (Piece("Medium Fluid Bunker", at, Up, Stock, "-y") is { } b)
                {
                    Config(b, ("fluid", "fuel"), ("fill", 100)); // (full of fuel when spawned in creative, as the first works' bunkers: Sean 2026-11-22)
                    bunkers.Add(b);
                }
            if (bunkers.Count > 0)
                Pipe(bunkers[0], "Fluid out", gen, "Fuel in", 4.5f);
            for (var k = 1; k < bunkers.Count; k++)
                Pipe(bunkers[k], "Fluid out", bunkers[0], "Fluid in", 5.5f);
            var banks = GenBatteries.Count(at => Piece("Ship Battery Bank", at, Up, Power) != null);
            Note($"power: a {Generator} ({WorksGeneratorParts.RateKw} kW) at ({GenAt.X}, {GenAt.Y}), {bunkers.Count} fuel bunker(s) piped to it, {banks} battery bank(s)");
        }

        /// <summary>A fuel pipe laid square through the air, as a chute (<see cref="Chute"/>).</summary>
        private void Pipe(VPart from, string fromPort, VPart to, string toPort, float height)
        {
            try
            {
                var (a, fa) = PortOf(from, fromPort);
                var (b, fb) = PortOf(to, toPort);
                Vector3 a1 = a + fa, b1 = b + fb;
                Link("pipe", from, to, fromPort, toPort, Power, false, null, Cut(a, a1, V(a1.X, height, a1.Z), V(b1.X, height, a1.Z), V(b1.X, height, b1.Z), b1));
                _links++;
            }
            catch (VehicleKitException ex)
            {
                Note($"a pipe {from.Name} -> {to.Name} not laid: {ex.Message}");
                _linkMissed++;
            }
        }
    }
}
