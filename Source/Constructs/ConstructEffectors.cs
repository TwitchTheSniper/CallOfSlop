using System.Numerics;

namespace CallOfSlop;

/// <summary>What sort of thing an effector is: the panels' count and how its arrow is drawn.</summary>
public enum EffectorKind : byte
{
    Thruster,
    Gimbal,
    Repulsor,
    Rotor,
    Surface,
    Wing, // a surface that lifts: Auto picks plane keys
    Gyro,
    Cyclic, // a helicopter rotor's disc tipping
}

/// <summary>One thing a stabilizer can command: a throttle, one axis of a nozzle, a flap. Its force and where it acts at a whole unit of command, body frame.</summary>
public struct CEffector
{
    public byte Source; // an index into ConstructEffectors.Sources
    public EffectorKind Kind;
    public ushort Part;
    public ushort Index; // its source's own list index at the scan (c.Thrusters, c.Rotors, c.Surfaces), checked against Part before use
    public byte Channel; // a part with several commands: which
    public bool Rcs; // a reaction-control jet (a design's RCS nozzle): on Ship keys turns and small pushes lean on these (ConstructFlight.Solve)
    // ...and with RCS by name, the share a weak way's push takes, leaning by force as with none: the turns' lean by name left a design's retros
    // (Drive Nozzle XS, as strong as an RCS jet) at 2% while its RCS burned at full on a stop (brief E, 2026-12-03).
    public float Lo, Hi; // what a command may be
    public Vector3 Force, At, Torque; // N at a unit of command, where (the body's rest frame), and any turn of its own (N m, a gyro's)
    public float Auth; // how much of that it has now: 0 dead, out of fuel or out of air
    public float Cmd; // what it is told, in Lo..Hi
}

/// <summary>
/// One family of parts a stabilizer can use. To add a family: a class here and a line in <see cref="ConstructEffectors.Sources"/>. <see cref="List"/> runs when the structure changes, on
/// server and client, and calls <see cref="FlightEffectors.Add"/> for each command it has (leaving out what a player has wired by hand); the other two run each tick on the server and allocate nothing.
/// </summary>
public interface IEffectorSource
{
    void List(Construct c, FlightEffectors found, byte source);

    /// <summary>How much of its listed force it has now (a jet in thin air, a repulsor high up, a surface at low speed). 0: leave it out.</summary>
    float Authority(Construct c, in CEffector e);

    void Command(Construct c, in CEffector e, float value);
}

/// <summary>What a stabilizer found on its construct: the list, the rows of what each does, and the mix (ConstructFlight.Refit, Mix).</summary>
public sealed class FlightEffectors
{
    public float ThrustShare = 1, RotorShare = 1; // the stabilizer's Thrust limit and Collective range, on the mix's upper bounds

    public const int Max = 128, Rows = 6; // (128: the bits of AliveA and AliveB)
    public const int Forward = 0, Up = 1, Right = 2, Pitch = 3, Roll = 4, Yaw = 5; // the rows of a demand: N along its axes, N m about them
    public readonly CEffector[] Items = new CEffector[Max];
    public int Count;
    public int Wanted; // what the scan would have listed with no cap (Caps.Hit past Max)
    public bool RcsNamed; // on Ship keys, some of its jets are RCS by name (CEffector.Rcs): turns are theirs alone
    public bool Leans; // Lean holds a first share, P what makes up the rest
    public readonly float[] A = new float[Max * Rows], P = new float[Max * Rows], Lean = new float[Max * Rows], LeanPush = new float[Max * Rows]; // what a unit does to each row (scaled), and the share of each row each takes; on Ship keys, the share leaning on the jets with the longest levers (ConstructFlight.Solve)
    public readonly float[] PeakPos = new float[3], PeakNeg = new float[3]; // the strongest single push each way along Forward, Up, Right, on the row's scale (ConstructFlight.Solve)
    public readonly float[] Scale = new float[Rows]; // what a whole row is, N or N m (0: nothing answers it)
    public readonly float[] Low = new float[Max], High = new float[Max], U = new float[Max];
    public int Thrusters, Gimbals, Cyclics, Repulsors, Rotors, Surfaces, Burners, Vents;
    public bool Wings;
    public ulong AliveA, AliveB; // what the mix was fitted to
    public Vector3 ComFitted;
    public int Can; // bit r: row r answers

    public void Clear()
    {
        Count = Wanted = 0;
        Thrusters = Gimbals = Cyclics = Repulsors = Rotors = Surfaces = Burners = Vents = 0;
        Wings = false;
        Can = 0;
        AliveA = AliveB = ulong.MaxValue;
    }

    /// <summary>Is there room for <paramref name="n"/> more (a part's commands go in together or not at all)? Counts what is left out.</summary>
    public bool Room(int n)
    {
        Wanted += n;
        return Count + n <= Max;
    }

    /// <summary>One command; false when the list is full (then the part is not the stabilizer's: it stays its wires' and its driver's).</summary>
    public bool Add(byte source, EffectorKind kind, int part, int channel, float lo, float hi, Vector3 force, Vector3 at, Vector3 torque = default, int index = 0, bool rcs = false)
    {
        if (Count >= Max)
            return false;
        Items[Count++] = new CEffector { Source = source, Kind = kind, Part = (ushort)part, Index = (ushort)index, Channel = (byte)channel, Rcs = rcs, Lo = lo, Hi = hi, Force = force, At = at, Torque = torque, Auth = 1 };
        switch (kind)
        {
            case EffectorKind.Thruster: Thrusters++; break;
            case EffectorKind.Gimbal: Gimbals++; break;
            case EffectorKind.Cyclic: Cyclics++; break;
            case EffectorKind.Repulsor: Repulsors++; break;
            case EffectorKind.Rotor: Rotors++; break;
            case EffectorKind.Surface: Surfaces++; break;
            case EffectorKind.Wing: Surfaces++; Wings = true; break;
        }
        return true;
    }

    /// <summary>Would a plane's keys suit it: wings, and its push is mostly forward (a helicopter's tail fin doesn't count).</summary>
    public bool Winged(Quaternion inv)
    {
        if (!Wings)
            return false;
        float front = 0, up = 0;
        for (var k = 0; k < Count; k++)
        {
            ref var e = ref Items[k];
            if (e.Kind is not (EffectorKind.Thruster or EffectorKind.Rotor))
                continue;
            var f = Vector3.Transform(e.Force, inv);
            front += MathF.Max(0, -f.Z);
            up += MathF.Max(0, f.Y);
        }
        return front >= up;
    }

    public bool CanDo(int row) => (Can & 1 << row) != 0;
}

public static class ConstructEffectors
{
    /// <summary>Every family (add a line). A source's index goes in <see cref="CEffector.Source"/>.</summary>
    public static readonly IEffectorSource[] Sources = [new ThrusterEffectors(), new RotorEffectors(), new SurfaceEffectors(), new GyroEffector()];

    /// <summary>Looks over the construct: the structure changed.</summary>
    public static void Scan(Construct c, FlightEffectors found)
    {
        found.Clear();
        for (var k = 0; k < Sources.Length; k++)
            Sources[k].List(c, found, (byte)k);
        if (found.Wanted > FlightEffectors.Max)
            Caps.Hit("effectors a stabilizer flies", FlightEffectors.Max, found.Wanted); // (past it a thruster, rotor or flap stays its wires' and its driver's)
        found.Burners = c.BurnerCount;
        found.Vents = c.CellCount;
    }

    /// <summary>The panels' line: "6 thrusters, 2 gimbals, 4 surfaces".</summary>
    public static string Found(FlightEffectors f)
    {
        var s = new System.Text.StringBuilder();
        void Item(int n, string one)
        {
            if (n > 0)
                s.Append(s.Length > 0 ? ", " : "").Append(n).Append(' ').Append(one).Append(n > 1 ? "s" : "");
        }
        Item(f.Thrusters, "thruster");
        Item(f.Gimbals, "gimbal");
        Item(f.Repulsors, "repulsor");
        Item(f.Rotors, "rotor");
        Item(f.Surfaces, "surface");
        Item(f.Burners, "burner");
        return s.Length > 0 ? s.ToString() : "nothing to fly with";
    }
}

/// <summary>Rotors and props on the body or a welded piece (one on a joint is left to its wires: it tilts). Throttle or collective, and a helicopter rotor's cyclic: the disc tips its push and its head turns the craft.</summary>
public sealed class RotorEffectors : IEffectorSource
{
    public void List(Construct c, FlightEffectors found, byte source)
    {
        var stab = c.StabCount > 0 ? c.Stabs[0].Part : -1;
        for (var k = 0; k < c.RotorCount; k++)
        {
            ref var r = ref c.Rotors[k];
            r.Scanned = false;
            if (r.Part >= c.PartCount || c.Parts[r.Part].D.Rotor is not { } d || !c.Rigid(r.Seg) || ThrusterEffectors.WiredByHand(c, r.Part, stab, 0))
                continue;
            if (!found.Room(d.Heli ? 3 : 1))
                continue;
            r.Scanned = true;
            ConstructRotor.Effector(c, k, out var at, out var dir, out _, out var twist);
            var force = ConstructRotor.FullPush(c, k); // (what it has when it runs: the circuit isn't up yet when the caches are made)
            found.Add(source, EffectorKind.Rotor, r.Part, 0, 0, 1, dir * force, at, twist, k);
            if (!d.Heli)
                continue;
            var tan = MathF.Tan(d.Cyclic);
            var fwd = -r.Fwd * tan;
            var right = r.Right * tan;
            found.Add(source, EffectorKind.Cyclic, r.Part, 1, -1, 1, fwd * force, at, Vector3.Cross(dir, fwd) * (force * d.Radius * d.HubMoment), k);
            found.Add(source, EffectorKind.Cyclic, r.Part, 2, -1, 1, right * force, at, Vector3.Cross(dir, right) * (force * d.Radius * d.HubMoment), k);
        }
    }

    public float Authority(Construct c, in CEffector e)
    {
        var k = ConstructRotor.Of(c, e.Part);
        if (k < 0 || !ConstructRotor.Live(c, k))
            return 0;
        var density = ConstructAir.Density(c.WorldCom);
        if (e.Channel == 0)
            return density;
        return MathF.Abs(c.Rotors[k].Thrust) / MathF.Max(1, ConstructRotor.FullPush(c, k));
    }

    public void Command(Construct c, in CEffector e, float value)
    {
        var k = ConstructRotor.Of(c, e.Part);
        if (k < 0)
            return;
        ref var r = ref c.Rotors[k];
        if (e.Channel == 0)
            r.Command = value;
        else if (e.Channel == 1)
            r.CommandX = value;
        else
            r.CommandY = value;
    }
}

/// <summary>Control surfaces, by what a full signal does at the speed they are listed at, and the square of the air speed from there. Wings that only lift aren't commanded; they count for picking the keys.</summary>
public sealed class SurfaceEffectors : IEffectorSource
{
    private const float ListSpeed = 40f;

    public void List(Construct c, FlightEffectors found, byte source)
    {
        var stab = c.StabCount > 0 ? c.Stabs[0].Part : -1;
        for (var k = 0; k < c.SurfaceCount; k++)
        {
            ref var s = ref c.Surfaces[k];
            s.Scanned = false;
            if (!s.Control)
            {
                found.Wings |= s.Cl0 > 0 || s.Area > 2;
                continue;
            }
            if (s.Part >= c.PartCount || !c.Rigid(s.Seg) || ThrusterEffectors.WiredByHand(c, s.Part, stab, 0) || !ConstructAero.Effector(c, k, ListSpeed, out var at, out var dir, out var force))
                continue;
            s.Scanned = found.Room(1) && found.Add(source, EffectorKind.Surface, s.Part, k, -1, 1, dir * force, at, default, k);
        }
    }

    public float Authority(Construct c, in CEffector e)
    {
        var rel = (c.Vel - ConstructAir.Wind(c.WorldCom)).LengthSquared();
        return MathF.Min(16, rel / (ListSpeed * ListSpeed)) * ConstructAir.Density(c.WorldCom);
    }

    public void Command(Construct c, in CEffector e, float value)
    {
        if (e.Channel < c.SurfaceCount)
            c.Surfaces[e.Channel].Command = value;
    }
}

/// <summary>Thrusters, the two axes of a nozzle, repulsors. One a wire from anything but its stabilizer sets is left to that wire. Solid boosters can't be commanded.</summary>
public sealed class ThrusterEffectors : IEffectorSource
{
    public void List(Construct c, FlightEffectors found, byte source)
    {
        var stab = c.StabCount > 0 ? c.Stabs[0].Part : -1;
        for (var k = 0; k < c.ThrusterCount; k++)
        {
            ref var t = ref c.Thrusters[k];
            ref var p = ref c.Parts[t.Part];
            var d = p.D;
            if (d.ThrustKind == ThrustKind.Solid)
                continue;
            var byHand = WiredByHand(c, t.Part, stab, 0);
            t.GimbalScanned = false;
            var mix = t.Mixer >= 0 ? ConstructPhysics.MixOf(c, t.Mixer).Push : 1f; // (a Mixture Controller's dial as it is at the rebuild: a wire that moves it is made up by feedback)
            // An RCS Thruster is an attitude jet on a design alone (brief E, 2026-12-03): a blueprint ship's (the Zero Day's Heavy RCS) turned on
            // them alone and its nose stayed 69 deg down after a look (--flight-check), so blueprints keep the mix they were tuned on.
            // Scanned only once it is on the list: one past the cap marked Scanned would wait for a command that never comes (Neon, 2026-11-29)
            t.Scanned = !byHand && found.Room(1) && found.Add(source, d.ThrustKind == ThrustKind.Repulsor ? EffectorKind.Repulsor : EffectorKind.Thruster, t.Part, 0, 0, 1, t.Dir * (d.ThrustForce * t.Cap * mix), t.At, default, k, d.ThrustRcs && c.HasDesign);
            var gp = ConstructBoost.GimbalOf(c, t);
            if (gp < 0 || d.ThrustGimbal > 0 && (WiredByHand(c, t.Part, stab, 1) || WiredByHand(c, t.Part, stab, 2)) || !found.Room(2))
                continue; // (the pitch and yaw wires are the bell's: a Gimbal Ring takes none)
            t.GimbalScanned = true;
            ref readonly var g = ref c.Parts[gp];
            var swing = ConstructAero.ThrowOf(g, g.D, g.D.ThrustGimbal) * (ConstructConfig.Get(g, g.D, CfgKey.Reverse, 0) >= 0.5f ? -1 : 1);
            found.Add(source, EffectorKind.Gimbal, t.Part, 1, -1, 1, Vector3.Cross(t.GimbalX, t.Dir) * (d.ThrustForce * t.Cap * mix * swing), t.At, default, k);
            found.Add(source, EffectorKind.Gimbal, t.Part, 2, -1, 1, Vector3.Cross(t.GimbalY, t.Dir) * (d.ThrustForce * t.Cap * mix * swing), t.At, default, k);
        }
    }

    public static bool WiredByHand(Construct c, int part, int stab, int port)
    {
        for (var w = 0; w < c.WireCount; w++)
            if (c.Wires[w].To == part && c.Wires[w].ToPort == port && c.Wires[w].From != stab)
                return true;
        return false;
    }

    /// <summary>Its thruster: the index it was listed with while that still holds the part, else a search (each tick, so no search at all in the usual case).</summary>
    private static int Find(Construct c, in CEffector e)
    {
        if (e.Index < c.ThrusterCount && c.Thrusters[e.Index].Part == e.Part)
            return e.Index;
        for (var k = 0; k < c.ThrusterCount; k++)
            if (c.Thrusters[k].Part == e.Part)
                return k;
        return -1;
    }

    public float Authority(Construct c, in CEffector e)
    {
        var k = Find(c, e);
        if (k < 0)
            return 0;
        ref var t = ref c.Thrusters[k];
        ref var p = ref c.Parts[e.Part];
        if (!ConstructPhysics.ThrusterLive(c, ref t, p))
            return 0;
        var d = p.D;
        var air = d.ThrustKind == ThrustKind.Air ? ConstructBoost.AirShare(c, c.WorldCom) : 1f;
        if (e.Channel > 0)
            return air * t.Level; // (a nozzle turns what is coming out of it)
        if (d.ThrustKind == ThrustKind.Repulsor)
            return ConstructBoost.Falloff(t.Gap == float.MaxValue ? d.RepulsorRange : t.Gap, d.RepulsorRange);
        return air * (1 + t.Ab * d.AbForce / d.ThrustForce); // (lit, an afterburner is that much more for each share of throttle)
    }

    public void Command(Construct c, in CEffector e, float value)
    {
        var k = Find(c, e);
        if (k < 0)
            return;
        ref var t = ref c.Thrusters[k];
        if (e.Channel == 0)
            t.Command = value;
        else if (e.Channel == 1)
            t.CommandX = value;
        else
            t.CommandY = value;
    }
}

/// <summary>The gyro in the stabilizer that flies the construct: a turn about its own up, nothing else.</summary>
public sealed class GyroEffector : IEffectorSource
{
    public void List(Construct c, FlightEffectors found, byte source)
    {
        if (c.StabCount == 0)
            return;
        ref var p = ref c.Parts[c.Stabs[0].Part];
        if (p.D.Gyro > 0)
            found.Add(source, EffectorKind.Gyro, c.Stabs[0].Part, 0, -1, 1, Vector3.Zero, p.Pos, Vector3.Transform(Vector3.UnitY, Rot24.Quat(p.Rot)) * -p.D.Gyro);
    }

    public float Authority(Construct c, in CEffector e) => c.Parts[e.Part].Working ? 1 : 0;

    public void Command(Construct c, in CEffector e, float value) => c.GyroNow += Vector3.Transform(e.Torque, c.Rot) * value;
}
