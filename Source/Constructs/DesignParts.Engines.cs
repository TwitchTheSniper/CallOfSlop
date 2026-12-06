using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the engines (Karl, 2026-12-01: the game's thrusters and all their add-ons in the Ship Designer, connected as the game's
/// engines are): an engine piece (<see cref="DesignEngines"/>) is built as the game's own parts, each a real part as a catalogue part piece
/// is (<see cref="Element.Real"/>): the bell's engine socket, a Round Module Socket of its size welded to the hull band it stands on, set
/// to take engines in the Opening style (Sean, 2026-12-03: "the sockets on the ship still aren't functional sockets"); the engine a module
/// on it, a Round Module Plug on the socket's face, the Drive Nozzle on the plug's top middle socket, and the train behind it, the first
/// add-on's front on the bell's train socket, each next one's front on the back of the one before, all on the bell's thrust line, back
/// through plug and plate. So the engine ejects, locks and swaps as any module does, and a player's own welded engine fits the socket. A
/// Retro pod keeps its pod: the bell on its front plate, the train on the bell's back. So <see cref="ConstructWorks"/> finds the train as it finds a built engine's (in line behind the mount, through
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
    internal static void InstallEngineParts()
    {
        DesignEngines.PartText ??= rel => Path.Combine(ConstructParts.Folder, rel) is var path && File.Exists(path) ? File.ReadAllText(path) : null;
        DesignEngines.GameMesh ??= GameMeshOf;
    }

    /// <summary>The game's own drawing of each part the designer has asked for, by name (<see cref="DesignEngines.GameMesh"/>); null: no such part.</summary>
    private static readonly Dictionary<string, List<(double[] Min, double[] Max, float[] P, byte[] C, bool Middle)>?> GameMeshes = new(StringComparer.Ordinal);

    /// <summary>The most parts kept drawn (the catalogue part piece takes any part, so a long session could ask for many).</summary>
    private const int MaxGameMeshes = 512;

    /// <summary>
    /// A part as the game draws it (Sean, 2026-12-02: the Ship Designer's sockets as the real in-game ones): every drawn box of its def, a
    /// plain box as six faces or a shaped one (cylinder, tube, wedge...) from the game's own shape mesh (<see cref="PartShapes.Mesh"/>, turned
    /// by the box's front as <see cref="CPartBox.Model"/> turns it), each face shaded by the way it faces as the designer shades its boxes, in
    /// the box's own colour (<see cref="ConstructPaint.BoxColour"/>, unpainted). Made once per part, in the part's frame.
    /// </summary>
    private static List<(double[] Min, double[] Max, float[] P, byte[] C, bool Middle)>? GameMeshOf(string name)
    {
        lock (GameMeshes)
        {
            if (GameMeshes.TryGetValue(name, out var have))
                return have;
        }
        List<(double[], double[], float[], byte[], bool)>? made = null;
        if (ConstructParts.Find(name) is { } d)
        {
            made = [];
            var p = new List<float>();
            var col = new List<byte>();
            foreach (var b in d.Boxes)
            {
                if (b.Hidden)
                    continue;
                p.Clear();
                col.Clear();
                var c = ConstructPaint.BoxColour(0, in b);
                var m = b.Model(0, b.Center);
                void Tri(Vector3 a0, Vector3 a1, Vector3 a2, Vector3 facing)
                {
                    var n = Vector3.Cross(a1 - a0, a2 - a0);
                    if (n.LengthSquared() < 1e-14f)
                        return;
                    if (Vector3.Dot(n, facing) < 0)
                        (a1, a2) = (a2, a1); // (wound to face out, as the designer's own boxes are)
                    n = Vector3.Normalize(Vector3.Dot(n, facing) < 0 ? -n : n);
                    // (shaded by its facing as DesignMesh.Box shades a box's faces: top 1, sides 0.85 to 0.95, bottom 0.7)
                    var f = Math.Clamp(0.85f + 0.15f * n.Y + 0.05f * n.Z, 0.6f, 1f);
                    var (r, g, bl) = ((byte)Math.Clamp(c.X * f * 255f, 0, 255), (byte)Math.Clamp(c.Y * f * 255f, 0, 255), (byte)Math.Clamp(c.Z * f * 255f, 0, 255));
                    foreach (var v in (ReadOnlySpan<Vector3>)[a0, a1, a2])
                    {
                        p.Add(v.X);
                        p.Add(v.Y);
                        p.Add(v.Z);
                        col.Add(r);
                        col.Add(g);
                        col.Add(bl);
                    }
                }
                if (b.Shape == 0)
                {
                    var (lo, hi) = (b.Center - b.Half, b.Center + b.Half);
                    Vector3 V(int i) => new((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
                    foreach (var (i0, i1, i2, i3, n) in BoxFaces)
                    {
                        Tri(V(i0), V(i1), V(i2), n);
                        Tri(V(i0), V(i2), V(i3), n);
                    }
                }
                else
                {
                    const int S = PartShapes.FloatsPerVertex;
                    var mesh = PartShapes.Mesh(b.Shape);
                    for (var k = 0; k + 3 * S <= mesh.Length; k += 3 * S)
                    {
                        Vector3 At(int o) => Vector3.Transform(new Vector3(mesh[k + o], mesh[k + o + 1], mesh[k + o + 2]), m);
                        Vector3 Nm(int o) => Vector3.TransformNormal(new Vector3(mesh[k + o + 3], mesh[k + o + 4], mesh[k + o + 5]), m);
                        Tri(At(0), At(S), At(2 * S), Nm(0) + Nm(S) + Nm(2 * S));
                    }
                }
                if (p.Count == 0)
                    continue;
                var (bl0, bh0) = (b.Center - b.Half, b.Center + b.Half);
                made.Add(([bl0.X, bl0.Y, bl0.Z], [bh0.X, bh0.Y, bh0.Z], [.. p], [.. col], b.Middle)); // (Middle: a module plate's, left out of a socket drawn open)
            }
        }
        lock (GameMeshes)
        {
            if (GameMeshes.Count >= MaxGameMeshes)
                GameMeshes.Clear();
            GameMeshes[name] = made;
        }
        return made;
    }

    /// <summary>A box's six faces by its corners (bit 0 x, 1 y, 2 z high), each wound out, and the way it faces.</summary>
    private static readonly (int, int, int, int, Vector3)[] BoxFaces =
    [
        (0, 2, 3, 1, -Vector3.UnitZ), (4, 5, 7, 6, Vector3.UnitZ), (0, 4, 6, 2, -Vector3.UnitX),
        (1, 3, 7, 5, Vector3.UnitX), (0, 1, 5, 4, -Vector3.UnitY), (2, 6, 7, 3, Vector3.UnitY),
    ];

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
        var (pa, pb, pc) = DesignEngines.PartAxes(p, a.W);
        var pod = DesignEngines.IsPod(p.Kind); // (a Retro pod: the pod stands on the skin by its bottom, its bell on its front plate, its train behind the bell)
        var lift = (float)DesignEngines.PodLift(p);
        Vector3 ax = V(pa), ay = V(pb), az = V(pc);
        var rot = Facing(az, ay);
        var q = Rot24.Quat(rot);
        var prev = -1; // (the element the next add-on is welded behind: the mount for the first)
        var prevBack = -1;
        var mountAt = a.At;
        var plugAt = -1; // (a socketed engine's plug element: the bell stands on it)
        var socketed = DesignEngines.Socketed(p.Kind);
        if (socketed)
            plugAt = -2; // (none made yet)
        // A socketed engine's reach behind the socket's face (the plug's face on it, the plate's back on the skin): its bell and train, so
        // the socket is set deep enough.
        var reach = 0f;
        var face = socketed ? (float)layout[0].At : 0;
        foreach (var (part, along, role) in layout)
            if (role is "head" or "train" && ConstructParts.Find(part.Name) is { } rt)
                reach = MathF.Max(reach, face - (float)along - rt.BoundsMin.Z);
        var plateRot = Facing(-ay, az); // (a socket's and a plug's own +y out of the skin, their +z along the engine's -y: DesignEngines.PlateFrame)
        var plateQ = Rot24.Quat(plateRot);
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
            var at = a.O + az * (float)along + (role == "mount" ? Vector3.Zero : ay * lift); // (its origin on the axis: a mount's and a bell's at the skin, a train piece's front where the one before ends)
            var flat = socketed && role is "mount" or "plug"; // (a socket or a plug: turned as a module plate, its module face on the skin)
            var (xr, xq) = flat ? (plateRot, plateQ) : (rot, q);
            if (flat)
            {
                if (t.ModSocket < 0)
                {
                    Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}: \"{part.Name}\" has no module face; the engine is made as structure");
                    return;
                }
                at = a.O + az * (float)along - Vector3.Transform(t.Sockets[t.ModSocket].At, plateQ); // (its face at along: the plate's back on the skin, the plug on the plate)
            }
            var bmid = at + Vector3.Transform((t.BoundsMin + t.BoundsMax) * 0.5f, xq);
            var bhalf = Rot24.ApplyHalf(xr, (t.BoundsMax - t.BoundsMin) * 0.5f);
            var x = role == "mount" ? e : new Element { Id = $"{e.Id}.e{n}", Kind = "engine", Name = part.Name };
            x.Boxes = [new ElementBox(bmid - bhalf, bmid + bhalf)];
            (x.BoxMin, x.BoxMax) = (bmid - bhalf, bmid + bhalf);
            x.Hulls = []; // (the real part collides as itself)
            x.Points = null;
            x.Runs = null;
            x.Mesh = null; // (and draws as itself)
            x.Kg = t.Mass;
            x.Rot = xr;
            (x.Real, x.StoreAt) = (part.Name, at);
            if (socketed && role == "mount")
            {
                // The engine socket: made as a design's module socket is (DesignParts.Turrets.cs, ModSockFinish), its solid frame its
                // boxes, set to take engines, Opening, as deep as the train reaches; nothing is fitted later (FitTurrets: no Turret).
                var boxes = new List<ElementBox>();
                for (var b = 0; b < t.SolidBoxes; b++)
                {
                    var mid = at + Vector3.Transform(t.Boxes[b].Center, plateQ);
                    var half = Rot24.ApplyHalf(plateRot, t.Boxes[b].Half);
                    boxes.Add(new ElementBox(mid - half, mid + half));
                }
                if (boxes.Count > 0)
                    x.Boxes = boxes;
                x.Real = "";
                x.Fn = ModSockFn;
                x.StoreScale = 1f;
                (x.SocketPart, x.SocketTakes, x.Turret, x.TurretJson) = (part.Name, EngineTakes, "", "");
                x.SocketDepth = reach + 0.1f;
                if (x.SocketDepth > ModuleSocketTable.ThroughCap)
                    Console.WriteLine($"[design] REFUSED part of the {p.Kind} {e.Id}: its train reaches {reach:0.0} m, deeper than an Opening socket's {ModuleSocketTable.ThroughCap:0} m: the socket is cut short and the engine won't refit"); // (the designer warns too: DesignEngines.Check)
            }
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
                    if (socketed)
                    {
                        x.RealSocket = 0; // (its design part's weld socket, ModSockFinish; its module face is that part's socket 1)
                        break;
                    }
                    x.RealSocket = Sock(pod ? "bottom" : "in"); // (welded to the band by its inner face, as a Hull Mount goes through a hull; a pod by its floor)
                    prev = a.At;
                    prevBack = x.RealSocket;
                    break;
                case "plug":
                {
                    els.Add(x);
                    plugAt = els.Count - 1;
                    x.RealSocket = t.ModSocket;
                    WeldBy(els, mountAt, 1, plugAt, t.ModSocket); // (plug face on plate face: the module sits on its socket, ModuleSockets.PlateOf)
                    break;
                }
                case "head":
                {
                    els.Add(x);
                    var hi = els.Count - 1;
                    x.RealSocket = Sock("mount");
                    if (plugAt >= 0)
                        WeldBy(els, plugAt, TopMiddle(ConstructParts.Need(els[plugAt].Real), t.Sockets[x.RealSocket].Class), hi, x.RealSocket);
                    else if (plugAt == -2)
                    {
                        Console.WriteLine($"[design] REFUSED the {p.Kind} {e.Id}: its plug wasn't made; the bell is left out");
                        els.RemoveAt(hi);
                        return;
                    }
                    else
                        WeldBy(els, mountAt, Sock2(els[mountAt], pod ? "mount" : "out"), hi, x.RealSocket);
                    if (pod || socketed)
                        (prev, prevBack) = (hi, Sock("train")); // (the train goes on the bell's back, through a pod's front plate or the plug and plate: ConstructWorks.InLine finds it there)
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

    /// <summary>What a designer engine's socket takes (<see cref="SocketSet"/>: an Engine socket, Opening).</summary>
    private const string EngineTakes = "engine";

    /// <summary>A plug's top middle socket (over its module face's middle, highest) of the bell's socket's class if it has one (a 3 m plug's
    /// middle is a Medium socket and a Small one together; a Small bell's mount takes only the Small: a blueprint of the ship refuses the other).</summary>
    private static int TopMiddle(ConstructPartDef t, byte want)
    {
        var f = t.Sockets[t.ModSocket].At;
        var best = -1;
        for (var s = 0; s < t.Sockets.Length; s++)
        {
            if (s == t.ModSocket || MathF.Abs(t.Sockets[s].At.X - f.X) >= 1e-3f || MathF.Abs(t.Sockets[s].At.Z - f.Z) >= 1e-3f)
                continue;
            if (best < 0 || t.Sockets[s].At.Y > t.Sockets[best].At.Y + 1e-3f
                || MathF.Abs(t.Sockets[s].At.Y - t.Sockets[best].At.Y) <= 1e-3f && t.Sockets[s].Class == want && t.Sockets[best].Class != want)
                best = s;
        }
        if (best >= 0 && t.Sockets[best].Class != want)
            Console.WriteLine($"[design] the {t.Name}'s middle socket is {ConstructParts.ClassNames[t.Sockets[best].Class]}, its bell's {ConstructParts.ClassNames[want]}: a blueprint of the ship will refuse the bell");
        return best < 0 ? 0 : best;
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

    /// <summary>The socket an element's weld to element <paramref name="other"/> is made by: a link's own (a real part's, or a designer engine socket's module face), else a real part's <see cref="Element.RealSocket"/>, else its part's first.</summary>
    private static int LinkSocketTo(Element e, int other) => e.RealLinkSocket is { } m && m.TryGetValue(other, out var s) ? s : e.Real.Length > 0 ? e.RealSocket : 0;

    public sealed partial class Element
    {
        /// <summary>A real element's socket for each weld that doesn't use its <see cref="RealSocket"/> (an engine's train: front and back), by the other element's index. Null: none.</summary>
        public Dictionary<int, int>? RealLinkSocket;

        /// <summary>A real part that pushes (an engine's bell): the flight computer counts it, and <see cref="Force"/>, <see cref="Exhaust"/> and <see cref="ThrustAt"/> say how (the part itself does the pushing).</summary>
        public bool RealThrust;
    }
}
