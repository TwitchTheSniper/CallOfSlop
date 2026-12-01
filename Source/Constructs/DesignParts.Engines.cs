using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the engines (Karl, 2026-12-01: the game's thrusters and all their add-ons in the Ship Designer, connected as the game's
/// engines are): an engine piece (<see cref="DesignEngines"/>) is built as the game's own parts, each a real part as a catalogue part piece
/// is (<see cref="Element.Real"/>): the bell's Hull Mount, welded to the hull band it stands on; the Drive Nozzle on the mount's out socket;
/// and the train behind it, the first add-on's front on the mount's in socket, each next one's front on the back of the one before, all
/// on the bell's thrust line. So <see cref="ConstructWorks"/> finds the train as it finds a built engine's (in line behind the mount, through
/// works pieces only) and its rules decide the push: the works the bell needs, the train's zones and bores, the function pieces.
/// <para>
/// Fuel: a design's tanks are plumbed to its engines as to its own drives (DesignParts.Power.cs): a thruster, or a bell's Fuel Injector,
/// on a body with a working design fuel tank is fed (Construct.FuelReaches, ConstructWorks.InjectorFed), with no pipes to lay.
/// </para>
/// </summary>
public static partial class DesignParts
{
    /// <summary>
    /// Hands the Ship Designer library the part files its engines are drawn from (<see cref="DesignEngines.PartText"/>), as the game's
    /// assembly loads, so every path that draws or checks a design (the designer, a tool run, a spawn) reads the same parts.
    /// </summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2255", Justification = "the library's part reader is set once, before anything draws a design")]
    internal static void InstallEngineParts() =>
        DesignEngines.PartText ??= rel => Path.Combine(ConstructParts.Folder, rel) is var path && File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>This file's kinds: the engine pieces.</summary>
    private static void RegisterEngines(KindTable k)
    {
        foreach (var kind in DesignEngines.Kinds)
            k.Piece(kind.Name, EnginePiece);
    }

    /// <summary>An engine piece's elements: its own is the mount; the bell and each add-on are elements of their own, welded in a line.</summary>
    private static void EnginePiece(in PieceAt a)
    {
        var (p, e, els) = (a.P, a.E, a.Els);
        var layout = DesignEngines.Layout(p);
        if (layout.Count < 2)
        {
            Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}: its parts aren't known; it is made as structure");
            return;
        }
        var (pa, pb, pc) = DesignEngines.PartAxes(a.W);
        Vector3 ax = V(pa), ay = V(pb), az = V(pc);
        var rot = Facing(az, ay);
        var q = Rot24.Quat(rot);
        var prev = -1; // (the element the next add-on is welded behind: the mount for the first)
        var prevBack = -1;
        var mountAt = a.At;
        for (var n = 0; n < layout.Count; n++)
        {
            var (part, along, role) = layout[n];
            if (ConstructParts.Find(part.Name) is not { } t)
            {
                Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}: the game has no part \"{part.Name}\"; {(n == 0 ? "the engine is made as structure" : "it and what is behind it are left out")}");
                if (n == 0)
                    return;
                break;
            }
            var at = a.O + az * (float)along; // (its origin on the axis: a mount's and a bell's at the skin, a train piece's front where the one before ends)
            var bmid = at + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, q);
            var bhalf = Rot24.ApplyHalf(rot, (t.BoundsMax - t.BoundsMin) * 0.5f);
            var x = role == "mount" ? e : new Element { Id = $"{e.Id}.e{n}", Kind = "engine", Name = part.Name };
            x.Boxes = [new ElementBox(bmid - bhalf, bmid + bhalf)];
            (x.BoxMin, x.BoxMax) = (bmid - bhalf, bmid + bhalf);
            x.Hulls = []; // (the real part collides as itself)
            x.Points = null;
            x.Runs = null;
            x.Mesh = null; // (and draws as itself)
            x.Kg = t.Mass;
            x.Rot = rot;
            (x.Real, x.StoreAt) = (part.Name, at);
            int Sock(string name)
            {
                for (var s = 0; s < t.Sockets.Length; s++)
                    if (t.Sockets[s].Name == name)
                        return s;
                Console.WriteLine($"[design] the {p.Kind} {e.Id}: \"{part.Name}\" has no \"{name}\" socket; welded by its first");
                return 0;
            }
            switch (role)
            {
                case "mount":
                    x.RealSocket = Sock("in"); // (welded to the band by its inner face, as a Hull Mount goes through a hull)
                    prev = a.At;
                    prevBack = x.RealSocket;
                    break;
                case "head":
                {
                    els.Add(x);
                    var hi = els.Count - 1;
                    x.RealSocket = Sock("mount");
                    WeldBy(els, mountAt, Sock2(els[mountAt], "out"), hi, x.RealSocket);
                    // (what the flight computer and the checks read: it pushes out of the skin, from its bell's mouth)
                    x.RealThrust = true;
                    x.Force = t.ThrustForce;
                    x.Exhaust = Vector3.Transform(Vector3.UnitZ, q);
                    x.ThrustAt = at + Vector3.Transform(t.ThrustAt, q);
                    x.Mouth = MathF.Max(0.1f, (t.BoundsMax.X - t.BoundsMin.X) * 0.4f);
                    break;
                }
                default:
                {
                    els.Add(x);
                    var ti = els.Count - 1;
                    x.RealSocket = Sock("back");
                    WeldBy(els, prev, prevBack, ti, Sock("front"));
                    (prev, prevBack) = (ti, x.RealSocket);
                    break;
                }
            }
        }
    }

    /// <summary>A real element's socket by name (its def's), or its own <see cref="Element.RealSocket"/>.</summary>
    private static int Sock2(Element e, string name)
    {
        if (ConstructParts.Find(e.Real) is { } t)
            for (var s = 0; s < t.Sockets.Length; s++)
                if (t.Sockets[s].Name == name)
                    return s;
        return e.RealSocket;
    }

    /// <summary>Welds two elements, each real one by the socket named here (the link's own: <see cref="Element.RealLinkSocket"/>).</summary>
    private static void WeldBy(List<Element> els, int a, int sa, int b, int sb)
    {
        Weld(els, a, b);
        (els[a].RealLinkSocket ??= [])[b] = sa;
        (els[b].RealLinkSocket ??= [])[a] = sb;
    }

    /// <summary>The socket a real element's weld to element <paramref name="other"/> names: that link's own, else its <see cref="Element.RealSocket"/>.</summary>
    private static int RealSocketTo(Element e, int other) => e.RealLinkSocket is { } m && m.TryGetValue(other, out var s) ? s : e.RealSocket;

    public sealed partial class Element
    {
        /// <summary>A real element's socket for each weld that doesn't use its <see cref="RealSocket"/> (an engine's train: front and back), by the other element's index. Null: none.</summary>
        public Dictionary<int, int>? RealLinkSocket;

        /// <summary>A real part that pushes (an engine's bell): the flight computer counts it, and <see cref="Force"/>, <see cref="Exhaust"/> and <see cref="ThrustAt"/> say how (the part itself does the pushing).</summary>
        public bool RealThrust;
    }
}
