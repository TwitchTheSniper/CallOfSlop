using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the hull cabinets (B3, docs/sandbox/CABINETS.md; the designer's DesignCabinets.cs lays and draws them): each column is an
/// element (<c>cab{id}</c>: its plinth, frames, trim close-out and rear plug panel), welded to its room's shell, and each working tier one more
/// (<c>cab{id}.{t}</c>) welded to it, worked by the game's own code for its fill:
/// <list type="bullet">
/// <item>Battery Drawer: a battery (<see cref="PartRole.Battery"/>, 10 kWh), charged and feeding the ship's circuit as any battery.</item>
/// <item>Fuel Cabinet: a fuel tank (<see cref="PartRole.FuelTank"/>, 150 L) in the ship's fuel pool.</item>
/// <item>Oxygen Bottles: an oxygen tank (the Oxygen Tank's <see cref="AirPart.Tank"/>, 1500 units) in its compartment's air.</item>
/// <item>CO2 Scrubber: the Life Support Unit's (<see cref="AirPart.Unit"/>), which keeps its compartment's air.</item>
/// <item>Stowage Locker, Food Stores, Tools and Spares, First Aid: a Shelf Bay 0.5's store scaled into the tier (one slot), listed by a
/// Smart terminal and saved as any shelf.</item>
/// <item>The rest (power board, coolant pump, water tank and reclaimer, air handler, flight computer, comms rack, shell bay, trim): structure
/// in the game for now; the designer's stats count them.</item>
/// </list>
/// A tier's fill is swapped in play with F (ConstructEditsCabinets.cs): its part becomes the tier's variant, key <c>cab{id}.{t}~{FILL}</c>
/// (<c>~-</c> empty), made here on first ask (<see cref="CabinetVariant"/>) with the same boxes and origin, so the swap is a def change in
/// place (as a press's die is): every weld, wire and index stays.
/// </summary>
public static partial class DesignParts
{
    private const string CabFn = "cab:";
    public const string CabinetKind = "cabinet tier";
    private const string StoreShelf = "Shelf Bay 0.5";

    /// <summary>Each fill's mass in its tier (kg, with the carcass's share): a fuel cabinet's fuel is the pool's, not its part's.</summary>
    private static float FillKg(string key) => key switch
    {
        "BAT" => 70, "FUL" => 40, "H2O" => 185, "O2" => 55, "SCR" => 30, "FAN" => 18, "COL" => 35, "H2F" => 25, "PDB" => 15, "AVX" => 14,
        "COM" => 16, "SBY" => 45, "TRM" => 4, "" => 8, _ => 20,
    };

    /// <summary>This file's element functions.</summary>
    private static void RegisterCabinets(KindTable k)
    {
        k.Fn(CabFn + "BAT", e =>
        {
            var d = Bare("Ship Battery S");
            d.NamedPorts = [];
            return d;
        }, (e, d) => d.BatteryCapacity = (float)(DesignCabinets.FillOf("BAT")!.Kwh * 3600));
        k.Fn(CabFn + "FUL", _ => Template.ShallowCopy(), (e, d) =>
        {
            d.Role = PartRole.FuelTank;
            d.FuelCapacity = (float)DesignCabinets.FillOf("FUL")!.FuelL;
        });
        k.Fn(CabFn + "O2", _ => AirStart("Oxygen Tank"), (e, d) => d.AirHolds = (ushort)Math.Min(ushort.MaxValue, DesignCabinets.FillOf("O2")!.O2));
        k.Fn(CabFn + "SCR", _ =>
        {
            var d = AirStart("Life Support Unit");
            d.ServiceAs = "Life Support Unit"; // (serviced as a room's unit is: its Tune, the shells' rounds, its filter cassettes by tube through its room's port; on a small ship the unit is often a cabinet's)
            return d;
        });
        if (!k.Fns.ContainsKey(StoreFn + StoreShelf))
            k.Fn(StoreFn + StoreShelf, StoreStart, StoreFinish);
    }

    /// <summary>The fills whose tier part is a store (a Shelf Bay 0.5's, scaled into the tier).</summary>
    public static bool CabinetStores(string key) => key is "STO" or "FOD" or "TLS" or "MED";

    /// <summary>Every column and its tiers, welded to its room's shell. Nothing for a stacked design (the designer refuses its columns).</summary>
    private static IEnumerable<int> AddCabinets(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        if (d.Cabinets.Count == 0 || d.Stacked)
            yield break;
        var made = 0;
        foreach (var l in DesignCabinets.LayAll(d))
        {
            if (!l.Ok)
            {
                Console.WriteLine($"[design] \"{d.Name}\": cabinet {l.C.Id} in {DesignScene.Name(l.R)} is left out: {l.Why}");
                continue;
            }
            var ri = d.Rooms.IndexOf(l.R);
            var shell = els.FindIndex(e => e.Kind == "floor" && (e.Id == $"room{ri}" || e.Id.StartsWith($"room{ri}.", StringComparison.Ordinal)));
            var col = CabinetColumn(l);
            els.Add(col);
            var ci = els.Count - 1;
            if (shell >= 0)
                Weld(els, shell, ci);
            for (var t = 0; t < 3; t++)
                if (CabinetTier(l, t, l.T[t].Fill) is { } tier)
                {
                    els.Add(tier);
                    Weld(els, ci, els.Count - 1);
                }
            made++;
            yield return els.Count;
        }
        Console.WriteLine($"[design] \"{d.Name}\": {made} hull cabinet columns");
    }

    private static Vector3 Vf(double x, double y, double z) => new((float)x, (float)y, (float)z);

    /// <summary>A box in the column's frame (x across either way round, up over the room's floor top, along z), in the ship's frame.</summary>
    private static ElementBox CabBox(DesignCabinets.Lay l, double xa, double xb, double y0, double y1, double z0, double z1) =>
        new(Vf(Math.Min(xa, xb), l.Floor + y0, z0), Vf(Math.Max(xa, xb), l.Floor + y1, z1));

    private static Element Meshed(string id, string kind, string name, float kg, DesignMesh m, List<ElementBox> boxes)
    {
        var e = new Element { Id = id, Kind = kind, Name = name, Kg = kg, Mesh = new LookBuilder(), Boxes = boxes };
        for (var t = 0; t < m.Tris; t++)
            e.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN));
        (e.BoxMin, e.BoxMax) = (boxes[0].Min, boxes[0].Max);
        foreach (var b in boxes)
            (e.BoxMin, e.BoxMax) = (Vector3.Min(e.BoxMin, b.Min), Vector3.Max(e.BoxMax, b.Max));
        return e;
    }

    /// <summary>The column's own element: its plinth and its trim tiers collide (each tier's fill is its own element).</summary>
    private static Element CabinetColumn(DesignCabinets.Lay l)
    {
        var (s, c) = (l.Side, l.C);
        var boxes = new List<ElementBox> { CabBox(l, l.Front + s * 0.03, l.Front + s * Math.Max(0.1, Math.Min(0.5, l.T[0].Depth)), 0.003, DesignCabinets.PlinthH - 0.004, c.Z0 + 0.006, c.Z1 - 0.006) };
        for (var t = 0; t < 3; t++)
            if (l.T[t].On && l.T[t].Trim)
                boxes.Add(CabBox(l, l.Front + s * 0.004, l.Front + s * Math.Max(0.05, l.T[0].Depth * 0.4), l.T[t].Y0, l.T[t].Y1, c.Z0 + 0.004, c.Z1 - 0.004));
        return Meshed($"cab{c.Id}", "cabinet", $"{DesignScene.Name(l.R)} cabinet column", 22, DesignCabinets.Frame(l), boxes);
    }

    /// <summary>
    /// A working tier's element with <paramref name="key"/> in it (empty: an open bay): its box the tier's whole bay whatever the fill, so
    /// every variant of a tier has one origin and a swap is a def change in place. Null: no tier there (off, or only trim).
    /// </summary>
    private static Element? CabinetTier(DesignCabinets.Lay l, int t, string key, bool variant = false)
    {
        var tl = l.T[t];
        if (!tl.On || tl.Trim)
            return null;
        var f = DesignCabinets.FillOf(key);
        if (f != null && (f.Tiers & (1 << t)) == 0)
            f = null; // (a fill that doesn't go in this tier: an open bay)
        key = f?.Key ?? "";
        var (s, c) = (l.Side, l.C);
        var back = s > 0 ? Math.Max(tl.Back0, tl.Back1) : Math.Min(tl.Back0, tl.Back1);
        var bay = CabBox(l, l.Front - s * 0.009, back - s * 0.012, tl.Y0 + 0.02, tl.Y1 - 0.004, c.Z0 + 0.022, c.Z1 - 0.022);
        var front = l.T[t].Front.Length > 0 && key == l.T[t].Fill ? l.T[t].Front : f?.Front ?? "";
        var mesh = DesignCabinets.FillMesh(l, t, key, front);
        var name = f != null ? $"{f.Name} ({DesignCabinets.TierNames[t]})" : $"open {DesignCabinets.TierNames[t]} bay";
        var id = $"cab{c.Id}.{t}" + (variant ? "~" + (key.Length > 0 ? key : "-") : "");
        var e = Meshed(id, CabinetKind, name, FillKg(key), mesh, [bay]);
        e.Role = key; // (which fill it holds: ConstructEditsCabinets reads it)
        if (f == null)
            return e;
        if (CabinetStores(key))
        {
            // A Shelf Bay 0.5's one slot, scaled into the bay (its part's footprint: x and z -0.125..0.375, up from -0.125), unturned.
            var depth = Math.Abs(back - l.Front);
            var sc = (float)Math.Clamp(Math.Min(Math.Min(depth - 0.06, tl.Y1 - tl.Y0 - 0.06), c.Width - 0.06) / 0.5, 0.3, 1.0);
            var mid = Vf((l.Front + back) / 2, l.Floor + tl.Y0 + 0.025, c.Z);
            e.Fn = StoreFn + StoreShelf;
            (e.StoreAt, e.StoreScale) = (mid - sc * new Vector3(0.125f, -0.125f, 0.125f), sc);
        }
        else if (Kinds.Value.Fns.ContainsKey(CabFn + key))
            e.Fn = CabFn + key;
        return e;
    }

    /// <summary>Designs read again for their cabinets' variants (by hash; a few at most a run).</summary>
    private static readonly Dictionary<string, List<DesignCabinets.Lay>> CabLays = new(StringComparer.Ordinal);

    /// <summary>
    /// A tier's element with another fill (<c>cab{id}.{t}~{FILL}</c>, <c>~-</c> empty), in its part's frame, as <see cref="ElementSteps"/>
    /// would make it: null when <paramref name="id"/> isn't one, or its column isn't in the design.
    /// </summary>
    private static Element? CabinetVariant(Made made, string hash, string id)
    {
        var tilde = id.IndexOf('~');
        if (tilde < 0 || !id.StartsWith("cab", StringComparison.Ordinal))
            return null;
        var dot = id.IndexOf('.');
        if (dot < 4 || dot > tilde || !int.TryParse(id.AsSpan(3, dot - 3), out var cid) || !int.TryParse(id.AsSpan(dot + 1, tilde - dot - 1), out var t) || t is < 0 or > 2)
            return null;
        var key = id[(tilde + 1)..];
        if (key == "-")
            key = "";
        else if (DesignCabinets.FillOf(key) == null)
            return null;
        List<DesignCabinets.Lay>? lays;
        lock (CabLays)
            if (!CabLays.TryGetValue(hash, out lays))
            {
                try
                {
                    lays = DesignCabinets.LayAll(ShipDesign.FromJson(made.E.Text));
                }
                catch (Exception ex) when (Bad(ex))
                {
                    lays = [];
                }
                if (CabLays.Count > 16)
                    CabLays.Clear();
                CabLays[hash] = lays;
            }
        if (lays.Find(x => x.C.Id == cid && x.Ok) is not { } l || CabinetTier(l, t, key, variant: true) is not { } e)
            return null;
        var one = new List<Element> { e };
        foreach (var _ in IntoFrames(one))
        {
        }
        return e;
    }

    /// <summary>A design part that is a cabinet's tier: its column's element id ("cab3.0"), its tier and the fill it holds ("" empty).</summary>
    public static bool CabinetTierOf(ConstructPartDef d, out string tierId, out int tier, out string fill)
    {
        (tierId, tier, fill) = ("", 0, "");
        if (!IsDesign(d))
            return false;
        Element el;
        lock (Interned)
        {
            if (!Info.TryGetValue(d, out var inf) || inf.El.Kind != CabinetKind)
                return false;
            el = inf.El;
        }
        var tilde = el.Id.IndexOf('~');
        tierId = tilde < 0 ? el.Id : el.Id[..tilde];
        tier = tierId[^1] - '0';
        fill = el.Role;
        return true;
    }

    /// <summary>The part key of this tier with <paramref name="fill"/> in it ("" empty): the design's own element when that is its fill.</summary>
    public static ConstructPartDef? CabinetSwapped(ConstructPartDef d, string tierId, string fill)
    {
        if (!Split(d.Name, out _, out _))
            return null;
        var baseName = d.Name[..(Prefix.Length + 18)] + tierId;
        if (Parse(baseName) is { } own && CabinetTierOf(own, out _, out _, out var ownFill) && ownFill == fill)
            return own;
        return Parse(baseName + "~" + (fill.Length > 0 ? fill : "-"));
    }
}
