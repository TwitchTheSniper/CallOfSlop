using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>A casemate's numbers as a key holds them (mm, deg, N m, deg/s): <see cref="CasemateGeom"/> less the masses, which follow from them.</summary>
public readonly record struct CasemateSpec(int N, int CollarInMm, int PivotHMm, int SockMm, int PostMm, int BallRMm, int LipMm, int Swing, int PitchMm, int Torque, int Speed);

/// <summary>A spinal cradle's numbers as a key holds them (mm, per mille, kg).</summary>
public readonly record struct SpinalSpec(int DMm, int GapMm, int RailMm, int DeepMm, int CollarPm, int Kg);

/// <summary>A hardpoint's bed made to its guns (Weapon Designer brief G1, mm): the guns, their pitch, a receiver's width and height, the saddle's length along z, the guns' bottom sockets' z, the guns' seat height over the plug's face, the saddle's middle's z from the guns' sockets, and the sides a piece on the gun takes (1: its left, -x, 2: its right), where no clamp cheek goes.</summary>
public readonly record struct BedSpec(int N, int PitchMm, int GunWMm, int GunHMm, int LenMm, int ZMm, int SeatMm, int OffMm, int Taken = 0);

public sealed partial class FixedMountParts
{
    private static double M(int mm) => mm / 1000.0;

    /// <summary>
    /// A hardpoint's bed (Weapon Designer brief G1): a plate on the plug's middle and, under each gun, a recoil mount: a slide plate on
    /// two rails, a buffer at its back and two clamps either side of the receiver. The guns stand on its "g0" .. "g3" sockets by their
    /// bottoms, side by side, pointing along -z. All made to the guns: their width, the receiver's length and the row's pitch.
    /// </summary>
    public static Part HardpointBed(string name, in BedSpec s)
    {
        var (n, pitch, gw, gh, len, zg, seat) = (s.N, M(s.PitchMm), M(s.GunWMm), M(s.GunHMm), M(s.LenMm), M(s.ZMm), M(s.SeatMm));
        var zs = zg + M(s.OffMm); // (the saddle's middle: under the receiver, its action included)
        var k = Math.Max(0.5, gw / 0.32); // (its details against an Autocannon's)
        var p = new Part(name, Small, Section,
            $"A hardpoint's bed for {(n == 1 ? "one gun" : $"{n} guns side by side")}: stand it on a Module Plug's middle and the guns on its saddles by their bottoms, pointing along -z. Each saddle is a recoil mount: a slide on two rails, a buffer behind and two clamps on the receiver. A generic ship fitting: it fits any ship.",
            role: "frame", tool: "welder", material: "steel", color: WeaponLook.Frame, group: Group);
        var span = (n - 1) * pitch + gw;
        var plate = 0.03 * Math.Min(2, k);
        var (z0, z1) = (Math.Min(zs - len / 2 - 0.04, -0.06), Math.Max(zs + len / 2 + 0.04 + 0.1 * k, 0.06)); // (the buffer behind; over the plug's middle, where it stands)
        Solid(p, -span / 2 - 0.06, 0.003, z0, span / 2 + 0.06, plate, z1, WeaponLook.Frame, "dirty steel"); // (the bed plate)
        WeaponLook.BoltRow(p, P(-span / 2 - 0.03, plate, z0 + 0.04), P(-span / 2 - 0.03, plate, z1 - 0.04), 1, 1, pitch: 0.2, boltRadius: 0.012, height: 0.014);
        WeaponLook.BoltRow(p, P(span / 2 + 0.03, plate, z0 + 0.04), P(span / 2 + 0.03, plate, z1 - 0.04), 1, 1, pitch: 0.2, boltRadius: 0.012, height: 0.014);
        for (var g = 0; g < n; g++)
        {
            var x = (g - (n - 1) / 2.0) * pitch;
            var hw = gw / 2;
            var slideTop = seat - 0.004; // (4 mm under the gun's bottom: no shared face)
            var railTop = Math.Max(plate + 0.01, seat * 0.45);
            foreach (var sx in new[] { -1, 1 })
                Solid(p, x + sx * hw * 0.35 - 0.02 * k, plate - 0.002, zs - len / 2, x + sx * hw * 0.35 + 0.02 * k, railTop, zs + len / 2, WeaponLook.Machined, "steel"); // (a rail)
            Solid(p, x - hw * 0.8, railTop - 0.003, zs - len / 2 + 0.02, x + hw * 0.8, slideTop, zs + len / 2 - 0.02, WeaponLook.Gunmetal, "steel"); // (the slide)
            // (the recoil buffer behind the slide: a cylinder along z, brass gland)
            WeaponLook.Cyl(p, 2, P(x, (railTop + slideTop) / 2, 0), 0.035 * k, zs + len / 2 - 0.01, zs + len / 2 + 0.09 * k, WeaponLook.Machined, "steel", segments: 12);
            WeaponLook.Cyl(p, 2, P(x, (railTop + slideTop) / 2, 0), 0.045 * k, zs + len / 2 + 0.07 * k, zs + len / 2 + 0.1 * k, WeaponLook.Bronze, "brass", segments: 12);
            // (two clamps: cheeks either side of the receiver, from the slide up a third of its height, bolted)
            foreach (var cz in new[] { zs - len * 0.3, zs + len * 0.3 })
                foreach (var sx in new[] { -1, 1 })
                {
                    if ((s.Taken & (sx < 0 ? 1 : 2)) != 0)
                        continue; // (a feed or an ammo box hangs on that side of the gun)
                    Solid(p, x + sx * (hw + 0.005), railTop, cz - 0.035 * k, x + sx * (hw + 0.005 + 0.035 * k), seat + gh * 0.33, cz + 0.035 * k, WeaponLook.Armour, "painted plating", paintable: true);
                    WeaponLook.Cyl(p, 0, P(0, seat + gh * 0.2, cz), 0.012 * k, x + sx * (hw + 0.005 + 0.035 * k), x + sx * (hw + 0.02 + 0.035 * k), WeaponLook.Machined, "steel", segments: 8, sign: sx);
                }
            p.Sock($"g{g}", P(x, seat, zg), "+y");
        }
        p.Sock("base", P(0, 0, 0), "-y");
        p.Set(("collider", "boxes"));
        var kg = Math.Round(n * (20 + 25 * k * k) + span * len * 40, 1);
        return p.Stats(kg, Math.Round(300 + kg * 6), 20);
    }
}
