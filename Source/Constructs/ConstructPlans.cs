using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace CallOfSlop;

/// <summary>One part a body is missing (<see cref="Construct.Plans"/>): its def, and where it goes, as a part has it (segment frame, Rot24 turn).</summary>
public sealed class CPlan
{
    public ConstructPartDef Def = null!;
    public Vector3 Pos;
    public byte Rot, Seg;
}

/// <summary>
/// Part-built bodies (brief V, the starter flatbed; brief S, the shuttle wreck: docs/sandbox/constructs/building-and-tools.md "Part-built
/// bodies"). A body placed part-built has named parts left off: each is a plan on the body (<see cref="Construct.Plans"/>: the part's
/// def, place, turn and segment as it was built), drawn as a ghost where it goes (ConstructRender.DrawPlanGhosts), and the parts are
/// supplied loose beside it (or by whatever placed it: a cache's crates). Fitting a part by hand with the attach tool (socket attach,
/// a wheel onto its hub's axle, the hands' ghost) at its plan's place, within <see cref="FitReach"/>, takes the plan off (<see cref="Settle"/>,
/// run as the host sends a changed body); a body with no plans left is whole. An unowned part-built body is a wreck no one owns (owner
/// 255) that never clears away as debris, and the first part fitted claims it, as building onto any wreck does.
/// <para>
/// What is left off comes from data (<see cref="Spec"/>): part names (a file part's name, or a design part's element id, its def's name),
/// each "Name" taking every match or "Name xN" the first N in part order; and whether the parts go loose beside it, its fuel and charge
/// are emptied and it is unowned. Plans go over the wire at the end of a body's Full (so a Patch carries a change) and in a save
/// ("PLAN" block), each part by its name (a made part by its key), so a joined client sees the ghosts.
/// </para>
/// </summary>
public static class ConstructPlans
{
    /// <summary>The most plans a body keeps.</summary>
    public const int Max = 64;

    /// <summary>How near a fitted part's origin must be to its plan's (m, in the segment's frame) to count as fitting it.</summary>
    public const float FitReach = 0.05f;

    /// <summary>What a part-built placing leaves off and how (data: an opening's or a site's <c>"partBuilt"</c>, Constructs/PartBuilt.json).</summary>
    public sealed class Spec
    {
        public string Name = "";
        public string Design = "";
        public readonly List<(string Part, int Count)> Missing = [];
        public bool Loose = true, EmptyTanks, FlatBattery, Unowned;

        /// <summary>
        /// <c>{"missing": ["Off-Road Wheel x2", "Battery Pack"], "loose": true, "emptyTanks": false, "flatBattery": false, "unowned": false}</c>
        /// (and <c>"name"</c>, <c>"design"</c> in a list's entry). Throws FormatException with the reason.
        /// </summary>
        public static Spec Parse(JsonNode node)
        {
            if (node is not JsonObject o)
                throw new FormatException("a part-built entry is an object");
            var s = new Spec { Name = (string?)o["name"] ?? "", Design = (string?)o["design"] ?? "" };
            if (o["missing"] is not JsonArray list || list.Count == 0)
                throw new FormatException("\"missing\" lists the parts left off");
            foreach (var n in list)
            {
                var t = ((string?)n ?? "").Trim();
                var count = 0;
                var x = t.LastIndexOf(" x", StringComparison.Ordinal);
                if (x > 0 && int.TryParse(t.AsSpan(x + 2), NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k > 0)
                    (t, count) = (t[..x].TrimEnd(), k);
                if (t.Length == 0)
                    throw new FormatException("an empty name in \"missing\"");
                s.Missing.Add((t, count));
            }
            s.Loose = (bool?)o["loose"] ?? true;
            s.EmptyTanks = (bool?)o["emptyTanks"] ?? false;
            s.FlatBattery = (bool?)o["flatBattery"] ?? false;
            s.Unowned = (bool?)o["unowned"] ?? false;
            return s;
        }
    }

    // ---- The shipped list (Constructs/PartBuilt.json): named part-built placings of shipped designs, for Creative's Designs tab and data

    private static List<Spec>? _shipped;

    /// <summary>Constructs/PartBuilt.json's entries (each with a name and a design), read once; a bad entry is refused with a log line.</summary>
    public static IReadOnlyList<Spec> Shipped => _shipped ??= LoadShipped();

    private static List<Spec> LoadShipped()
    {
        var list = new List<Spec>();
        var path = Path.Combine(AppContext.BaseDirectory, "Constructs", "PartBuilt.json");
        if (!File.Exists(path))
            return list;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })?["partBuilt"] is not JsonArray arr)
                throw new FormatException("no \"partBuilt\" list");
            foreach (var n in arr)
                try
                {
                    var s = Spec.Parse(n!);
                    if (s.Name.Length == 0 || s.Design.Length == 0)
                        throw new FormatException("an entry names itself and its design (\"name\", \"design\")");
                    list.Add(s);
                }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException)
                {
                    Console.WriteLine($"[partbuilt] REFUSED an entry of {path}: {ex.Message}");
                }
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or IOException)
        {
            Console.WriteLine($"[partbuilt] REFUSED {path}: {ex.Message}");
        }
        return list;
    }

    public static Spec? FindShipped(string name) => Shipped.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ---- Placing part-built (server)

    /// <summary>
    /// Server: leaves <paramref name="spec"/>'s parts off <paramref name="c"/> (just built), each as a plan, and does the rest the spec asks
    /// (the parts dropped loose beside it, fuel and charge emptied, unowned). A name that matches nothing, a joint's part (its segment would
    /// go with it) and anything past <see cref="Max"/> are refused with a log line. Returns how many parts were left off.
    /// </summary>
    public static int Apply(ConstructWorld world, Construct c, Spec spec)
    {
        if (c.Dirty)
            c.Rebuild();
        var doomed = new bool[c.PartCount];
        var plans = c.Plans ?? [];
        foreach (var (name, count) in spec.Missing)
        {
            var took = 0;
            for (var i = 0; i < c.PartCount && (count == 0 || took < count); i++)
            {
                if (doomed[i] || !c.DefOf(i).Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsJointPart(c, i))
                {
                    Console.WriteLine($"[partbuilt] REFUSED leaving the {name} (part {i}) off construct {c.Id}: it carries a joint, whose parts would go with it");
                    continue;
                }
                if (plans.Count >= Max)
                {
                    Console.WriteLine($"[partbuilt] REFUSED leaving more parts off construct {c.Id}: it has {Max} missing already");
                    break;
                }
                ref var p = ref c.Parts[i];
                plans.Add(new CPlan { Def = p.D, Pos = p.Pos, Rot = p.Rot, Seg = p.Seg });
                doomed[i] = true;
                took++;
            }
            if (took == 0)
                Console.WriteLine($"[partbuilt] REFUSED \"{name}\" on construct {c.Id}: it has no part by that name (a part file's name, or a design part's element id)");
            else if (count > 0 && took < count)
                Console.WriteLine($"[partbuilt] construct {c.Id} has only {took} \"{name}\" to leave off of {count} asked");
        }
        var n = plans.Count - (c.Plans?.Count ?? 0);
        if (n == 0)
            return 0;
        var before = c.PartCount;
        var joints = c.JointCount;
        var defs = new List<ConstructPartDef>(n);
        for (var k = plans.Count - n; k < plans.Count; k++)
            defs.Add(plans[k].Def);
        world.RemoveParts(c, doomed);
        if (c.PartCount != before - n)
            Console.WriteLine($"[partbuilt] construct {c.Id}: {before - n - c.PartCount} part(s) hung only on what was left off and split away with it");
        if (c.JointCount != joints)
            Console.WriteLine($"[partbuilt] construct {c.Id}: its joints went from {joints} to {c.JointCount}: the plans' segments may be off");
        c.Plans = plans;
        c.PlanNote = null;
        if (spec.EmptyTanks)
            c.Fuel = 0;
        if (spec.FlatBattery)
            c.Charge = 0;
        if (spec.Unowned)
            (c.Owner, c.Wreck) = (255, true);
        if (spec.Loose)
            DropBeside(world, c, defs);
        world.StructureDirty.Add(c.Id);
        Console.WriteLine($"[partbuilt] construct {c.Id} placed part-built: {n} part(s) left off ({string.Join(", ", defs.GroupBy(d => d.Name).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key))}){(spec.Loose ? ", loose beside it" : "")}{(spec.Unowned ? ", unowned" : "")}");
        return n;
    }

    private static bool IsJointPart(Construct c, int part)
    {
        for (var j = 0; j < c.JointCount; j++)
            if (c.Joints[j].Hinge == part || c.Joints[j].Freeform && c.Joints[j].Child == part)
                return true;
        return false;
    }

    /// <summary>The left-off parts as loose parts in a row beside the body (its +x side, a metre out), resting on the ground.</summary>
    private static void DropBeside(ConstructWorld world, Construct c, List<ConstructPartDef> defs)
    {
        var right = Vector3.Transform(Vector3.UnitX, c.Rot);
        var fwd = Vector3.Transform(Vector3.UnitZ, c.Rot);
        var up = Vector3.Transform(Vector3.UnitY, c.Rot);
        var (lo, hi) = (c.LocalMin, c.LocalMax);
        var along = lo.Z;
        foreach (var d in defs)
        {
            var size = d.BoundsMax - d.BoundsMin;
            var half = MathF.Max(size.X, size.Z) * 0.5f;
            var at = c.Pos + right * (hi.X + 1f + half) + fwd * (along + half) + up * (lo.Y + size.Y * 0.5f + 0.3f);
            along += half * 2 + 0.4f;
            if (ConstructEdits.DropLoose(world, d, at, c.Rot) is null)
                Console.WriteLine($"[partbuilt] REFUSED dropping the {d.Name} beside construct {c.Id}: the world is full");
        }
    }

    // ---- Fitting (server)

    /// <summary>
    /// Server, as a changed body is sent (Game.SandboxFlushBodies) or merged: every plan with a part of its def fitted at its place (its
    /// origin within <see cref="FitReach"/> on its segment, turned as it was, or any turn for a wheel, which spins on its axle) comes off.
    /// True when one did.
    /// </summary>
    public static bool Settle(Construct c)
    {
        if (c.Plans is not { Count: > 0 } plans)
            return false;
        var took = false;
        for (var k = plans.Count - 1; k >= 0; k--)
        {
            var pl = plans[k];
            if (pl.Seg > c.JointCount)
            {
                // (its segment is gone: the body split or lost a joint, so the ghost has nowhere to go)
                Console.WriteLine($"[partbuilt] construct {c.Id}: the {pl.Def.Name}'s ghost dropped: its segment {pl.Seg} is gone ({c.JointCount} joints)");
                plans.RemoveAt(k);
                took = true;
                continue;
            }
            for (var i = 0; i < c.PartCount; i++)
            {
                ref var p = ref c.Parts[i];
                if (p.Seg != pl.Seg || !Same(p.D, pl.Def) || Vector3.DistanceSquared(p.Pos, pl.Pos) > FitReach * FitReach)
                    continue;
                if (p.Rot != pl.Rot && pl.Def.Role != PartRole.Wheel)
                    continue;
                Console.WriteLine($"[partbuilt] construct {c.Id}: the {pl.Def.Name} is fitted ({plans.Count - 1} missing)");
                plans.RemoveAt(k);
                took = true;
                break;
            }
        }
        if (plans.Count == 0)
            c.Plans = null;
        if (took)
            c.PlanNote = null;
        return took;
    }

    private static bool Same(ConstructPartDef a, ConstructPartDef b) => ReferenceEquals(a, b) || a.Name == b.Name;

    /// <summary>Server: a body merged into another (ConstructWorld.Merge): its plans come along in the other's frame, as its parts do.</summary>
    public static void Merge(Construct a, Construct b, Vector3 offset, byte turn, byte seg, byte joints)
    {
        if (b.Plans is not { Count: > 0 } from)
            return;
        var to = a.Plans ??= [];
        foreach (var pl in from)
        {
            if (to.Count >= Max)
                break;
            var inBody = b.FrameOf(pl.Seg) == 0;
            to.Add(new CPlan
            {
                Def = pl.Def,
                Pos = inBody ? ConstructWorld.Quantise(offset + Rot24.Apply(turn, pl.Pos)) : pl.Pos,
                Rot = inBody ? Rot24.Compose(turn, pl.Rot) : pl.Rot,
                Seg = pl.Seg == 0 ? seg : (byte)(pl.Seg + joints),
            });
        }
        b.Plans = null;
        a.PlanNote = null;
    }

    // ---- The wire and the save

    /// <summary>A body's plans at the end of its Full: u8 count, then each part (as the part list has it: an id, or a made part's key), its pos (cm), turn and segment.</summary>
    public static void Write(PacketWriter w, Construct c)
    {
        var n = Math.Min(c.Plans?.Count ?? 0, Max);
        w.U8((byte)n);
        for (var k = 0; k < n; k++)
        {
            var pl = c.Plans![k];
            if (pl.Def.RuntimeMade)
                Extrusion.Write(w, pl.Def);
            else
                w.U16(pl.Def.Id);
            w.CmVec(pl.Pos).U8(pl.Rot).U8(pl.Seg);
        }
    }

    public static void Read(ref PacketReader r, Construct c)
    {
        c.Plans = null;
        c.PlanNote = null;
        if (r.Remaining < 1)
            return; // (an older Full)
        int n = r.U8();
        if (n > Max)
            throw new MalformedPacketException($"{n} missing parts");
        for (var k = 0; k < n; k++)
        {
            var def = r.U16();
            if (def == Extrusion.WireMark)
                def = Extrusion.Read(ref r);
            var pos = r.CmVec();
            var rot = r.U8();
            var seg = r.U8();
            if (ConstructParts.Get(def) is not { } pd || rot >= Rot24.Count)
                throw new MalformedPacketException($"missing part {k}: unknown type {def} or turn {rot}");
            (c.Plans ??= []).Add(new CPlan { Def = pd, Pos = pos, Rot = rot, Seg = seg });
        }
    }

    /// <summary>A body's plans for a save ("PLAN" block, WorldSaveBodies.cs): u16 count, each its part's name, pos, turn and segment. Null: none.</summary>
    public static byte[]? SaveBytes(Construct c)
    {
        if (c.Plans is not { Count: > 0 } plans)
            return null;
        var w = new PacketWriter(16 + plans.Count * 80);
        w.Begin((Msg)0);
        w.U16((ushort)Math.Min(plans.Count, Max));
        for (var k = 0; k < plans.Count && k < Max; k++)
            w.Str(plans[k].Def.Name).F32(plans[k].Pos.X).F32(plans[k].Pos.Y).F32(plans[k].Pos.Z).U8(plans[k].Rot).U8(plans[k].Seg);
        return w.Span[1..].ToArray();
    }

    public static void LoadBytes(Construct c, byte[] bytes)
    {
        var r = new PacketReader(bytes);
        int n = r.U16();
        List<CPlan>? list = null;
        for (var k = 0; k < n && k < Max; k++)
        {
            var name = r.Str();
            var pos = new Vector3(r.F32(), r.F32(), r.F32());
            var rot = r.U8();
            var seg = r.U8();
            if (ConstructParts.Find(name) is not { } d || rot >= Rot24.Count)
            {
                Console.WriteLine($"[partbuilt] construct {c.Id}'s missing \"{name}\" isn't a part this build knows: dropped");
                continue;
            }
            (list ??= []).Add(new CPlan { Def = d, Pos = pos, Rot = rot, Seg = seg });
        }
        c.Plans = list;
        c.PlanNote = null;
    }

    /// <summary>The look line's note on a part-built body: what it is missing ("missing: Off-Road Wheel x2, Battery Pack"), or null. Kept on the body until its plans change.</summary>
    public static string? Note(Construct c)
    {
        if (c.Plans is not { Count: > 0 } plans)
            return null;
        return c.PlanNote ??= MakeNote(plans);
    }

    private static string MakeNote(List<CPlan> plans)
    {
        var sb = new System.Text.StringBuilder("missing: ");
        var first = true;
        for (var k = 0; k < plans.Count; k++)
        {
            var name = plans[k].Def.Name;
            var seen = false;
            for (var j = 0; j < k && !seen; j++)
                seen = plans[j].Def.Name == name;
            if (seen)
                continue;
            var n = 0;
            for (var j = k; j < plans.Count; j++)
                n += plans[j].Def.Name == name ? 1 : 0;
            sb.Append(first ? "" : ", ").Append(name);
            if (n > 1)
                sb.Append(" x").Append(n);
            first = false;
        }
        return sb.ToString();
    }
}
