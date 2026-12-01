using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Hull cabinets in play (B3, docs/sandbox/CABINETS.md): F on a cabinet's tier of a design ship. Holding a cabinet fill (a "Cabinet ..." part,
/// made at an Assembler) F fits it, the fill that was there coming back as its part (a beacon's network, the inventory, or to the player);
/// with empty hands F takes a working fill out (a store tier opens instead, as any shelf). The tier's part becomes its variant with the new
/// fill in place (<see cref="DesignParts.CabinetSwapped"/>), so the ship's battery, fuel, air and stores follow at once.
/// </summary>
public sealed partial class ConstructEdits
{
    /// <summary>F on part <paramref name="part"/>: true when it is a cabinet's tier and F did something there (<paramref name="why"/> null), or was refused.</summary>
    private bool CabinetUse(ConstructWorld world, byte player, Vector3 eye, Construct c, int part, ConstructPartDef d, out string? why)
    {
        why = null;
        if (!DesignParts.CabinetTierOf(d, out var tierId, out var tier, out var fill))
            return false;
        ref var h = ref Hands[player];
        var held = h.Held != ConstructParts.None ? ConstructParts.Get(h.Held) : null;
        var put = held != null ? DesignCabinets.FillByPart(held.Name) : null;
        if (put == null && (fill.Length == 0 || DesignParts.CabinetStores(fill)))
        {
            if (fill.Length == 0)
            {
                why = $"an open {DesignCabinets.TierNames[tier]} bay: hold a cabinet fill (Assembler, Cabinets) and press F to fit it";
                return true;
            }
            return false; // (a store: F opens it as any shelf)
        }
        if (Contested(c, player) is { } defended)
        {
            why = defended;
            return true;
        }
        if (SalvageRefusal(c, player) is { } theirs)
        {
            why = theirs;
            return true;
        }
        if (c.Parts[part].Broken)
        {
            why = "that cabinet is wrecked";
            return true;
        }
        if (put != null && (put.Tiers & (1 << tier)) == 0)
        {
            why = $"{("AEIOU".Contains(put.Name[0]) ? "an" : "a")} {put.Name} doesn't go in a {DesignCabinets.TierNames[tier]} tier ({Tiers(put.Tiers)})";
            return true;
        }
        if (put != null && put.Key == fill)
        {
            why = $"it already holds a {put.Name}";
            return true;
        }
        if (world.StoreOf(c, part) is { } st && (st.Items > 0 || st.Amount > 0 || st.ItemCount > 0))
        {
            why = "empty it first";
            return true;
        }
        var oldFill = DesignCabinets.FillOf(fill);
        var oldPart = oldFill != null ? ConstructParts.Find(oldFill.Part) : null;
        if (oldFill != null && oldPart == null)
        {
            why = $"no catalogue part \"{oldFill.Part}\" to take it out as";
            return true;
        }
        if (DesignParts.CabinetSwapped(d, tierId, put?.Key ?? "") is not { } e)
        {
            why = "that cabinet can't take it (see the log)";
            Console.WriteLine($"[cabinets] {d.Name}: no variant of {tierId} with {(put?.Key ?? "nothing")}: {DesignParts.LastRefusal}");
            return true;
        }
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        var where = t + Vector3.Transform(c.Parts[part].Pos, q);
        if (put != null)
        {
            // (the fill leaves the hands in Creative too: a fill taken out and pressed back in stayed held there, read as a copy, Karl 2026-12-01;
            // Refill takes nothing from the stores in Creative)
            h.Held = ConstructParts.None;
            Refill(world, player, ref h, held!, eye);
        }
        Swap(world, c, part, d, e);
        if (oldPart != null)
        {
            if ((put == null || InfiniteParts) && h.Held == ConstructParts.None)
                h.Held = oldPart.Id; // (taken out by hand: into the hands, to fit elsewhere)
            else if (!InfiniteParts)
                ReturnFromAid(world, player, oldPart, eye, where + Vector3.Transform(Vector3.UnitY, q) * 0.4f);
        }
        Notices.Add((player, put != null ? oldFill != null ? $"Cabinet: {oldFill.Name} out, {put.Name} in" : $"Cabinet: {put.Name} fitted" : $"Cabinet: {oldFill!.Name} taken out"));
        Done.Add($"player {player}: cabinet {tierId} on construct {c.Id}: {fill} -> {put?.Key ?? "-"}");
        return true;
    }

    private static string Tiers(int bits) => string.Join(" or ", Enumerable.Range(0, 3).Where(t => (bits & (1 << t)) != 0).Select(t => DesignCabinets.TierNames[t]));

    /// <summary>
    /// The tier's part becomes <paramref name="e"/> in place (its box and origin are its old one's: DesignParts.CabinetTier), as a press's
    /// die changes: its index, welds and wires stay. A fill goes in empty (no charge, fuel or oxygen: a fill taken out and fitted
    /// again must not make any); the ship's capacity rises and its reactor, pumps and compressor fill it. What the old one held goes with it.
    /// </summary>
    private static void Swap(ConstructWorld world, Construct c, int part, ConstructPartDef d, ConstructPartDef e)
    {
        ref var p = ref c.Parts[part];
        world.SwapStore(ref p, e);
        p.Def = e.Id;
        p.Health = e.Health * MathF.Min(1, p.Health / MathF.Max(1, d.Health));
        p.Rounds = 0;
        p.Setting = e.DefaultSetting;
        p.State = 0;
        p.Count = 0;
        p.Out = p.OutNext = 0;
        ConstructConfig.Init(ref p, e);
        c.TreeStale();
        c.FuseMassStale();
        c.Dirty = true;
        c.Wake();
        world.StructureDirty.Add(c.Id);
        c.Rebuild();
        c.Fuel = MathF.Min(c.Fuel, c.FuelCapacity()); // (a fuel cabinet taken out takes its share; Rebuild clamps the charge)
    }
}
