using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's side of the pit (ore extraction kit, brief I, Sean 2026-12-01; design page "Watching the pit" and "Gaps"): a Line
/// Console's sixth Role, Extraction. Its Run wires bring the pit's pieces into the planner's network beside its line machines: the rigs (a
/// Cutter Chain, a Bucket Wheel or Rim Arc, a Bucket Ladder Chain, a drill's Rotary Head) and the bulk pieces (a Surge Hopper, a Belt Sorter,
/// a Stockpile Pad, a Stacker Head). The Lines tab shows each Extraction line's rigs, the ore a second they dig and whether they stall; the
/// Gaps tab compares the ore a second the network's rigs dig against what its smelters take of that ore and names the short side ("iron ore
/// 38/s in, smelters take 57/s: add a 6 m wheel or a drill"). A rig's rate is its nominal one (a wheel's 0.000374 D^3 m3/s, a ladder's
/// 0.105 b^2, a chain's power over dirt's cutting energy, a drill head's rated rate) at the ore body's grade under it (grade x 100 units a
/// cubic metre), so the check reads the same on every peer and before the rig has cut a thing. Nothing here allocates.
/// </summary>
public static class PlannerExtraction
{
    /// <summary>A pit piece a Line Console's Run wire brings into the planner's network.</summary>
    public static bool IsPiece(ConstructPartDef d) => IsRig(d) || d.BeltPiece is BeltPiece.Hopper or BeltPiece.Sorter || d.Stockpile != StockpilePiece.None;

    /// <summary>A rig: what digs (a cutter, a drill's Rotary Head).</summary>
    public static bool IsRig(ConstructPartDef d) => d.IsCutter || d.Drill == DrillPiece.Head;

    /// <summary>The pit pieces on console <paramref name="console"/>'s Run wires (port 0), in wire order, each once, into <paramref name="into"/>. Returns the count.</summary>
    public static int Pieces(Construct c, int console, Span<int> into)
    {
        var n = 0;
        for (var k = 0; k < c.RouteCount && n < into.Length; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type != RouteType.Data || r.Source != console || r.SourcePort != 255 || !r.FedEnd || r.To >= c.PartCount || !IsPiece(c.DefOf(r.To)))
                continue;
            if (!into[..n].Contains(r.To))
                into[n++] = r.To;
        }
        return n;
    }

    /// <summary>
    /// A rig's nominal ore a second and the ore it digs (0: no ore body under it, or not a rig; then <paramref name="m3"/> still says how much
    /// ground a second it takes).
    /// </summary>
    public static float RigRate(ConstructWorld world, Construct c, int part, out byte material, out float m3)
    {
        material = 0;
        m3 = 0;
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (p.Broken || !IsRig(d))
            return 0;
        c.WorldFrame(p.Seg, out var q, out var t);
        Vector3 tip;
        float rate;
        if (d.Cutter is { } cd)
        {
            m3 = cd.Rate > 0 ? cd.Rate : d.PowerDraw / ConstructCutters.DirtEnergy;
            var reach = cd.IsWheel ? cd.Root : cd.Nose;
            tip = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, reach), q);
            tip -= GravityFrames.UpAt(tip) * cd.Half;
            rate = -1; // (from the grade under it)
        }
        else
        {
            tip = t + Vector3.Transform(p.Pos, q);
            rate = d.GatherRate; // (a drill head's rate at its rated bit: ConstructDrillRig.Rate)
        }
        if (world.Resources is not { } field)
            return 0;
        var up = GravityFrames.UpAt(tip);
        foreach (var down in (ReadOnlySpan<float>)[0.5f, 3f, 10f, 25f])
        {
            if (field.OreAt(tip - up * down, out var grade, out _) is not { } kind || RecyclingTable.Current.IdOf(kind.Material) is var mat && mat == 0)
                continue;
            if (rate >= 0 && d.Cutter == null)
                m3 = rate / MathF.Max(grade * 100f, 1f);
            material = mat;
            return rate >= 0 ? rate : m3 * grade * 100f;
        }
        return 0;
    }

    /// <summary>Is a rig at work now (its store's Busy, on the wire), stalled (no power, or its bin full with nowhere to go), or waiting.</summary>
    public static PlannerRowState RigState(ConstructWorld world, Construct c, int part)
    {
        if (world.StoreOf(c, part) is not { } st || c.Parts[part].Broken)
            return PlannerRowState.Stuck;
        if (st.Held)
            return PlannerRowState.Idle;
        if (!ConstructRecycler.Powered(world, c, part))
            return PlannerRowState.Stuck;
        if (st.Busy)
            return PlannerRowState.Running;
        return st.Amount >= ConstructStorage.Capacity(c, part, st) ? PlannerRowState.Stuck : PlannerRowState.Waiting;
    }

    /// <summary>What a refiner on the network takes of <paramref name="material"/> a second at its rate (0: it doesn't work it).</summary>
    public static float TakeRate(Construct c, int part, byte material)
    {
        var d = c.DefOf(part);
        if (!d.IsRefiner || d.RefineMix || c.Parts[part].Broken || RefiningTable.Current.Find(d.RefineMachine, material) is not { } r || r.MinTier > d.Tier || r.Ticks <= 0)
            return 0;
        var work = ConstructRefining.RefineOf(c, part).Work;
        return r.UnitsIn * (work / (float)(r.Ticks * ConstructRefining.Milli)) * (World.TickRate / (float)ConstructRefining.Every);
    }

    /// <summary>
    /// The ore materials refiners on a network take, with their rate, into the view's ore table: a refiner set to a recipe takes that ore
    /// (and marks it asked for), one on Auto any ore its recipes work.
    /// </summary>
    internal static void Takes(Construct c, ReadOnlySpan<int> members, Span<byte> mats, Span<float> take, Span<bool> asked, ref int n)
    {
        foreach (var m in members)
        {
            var d = c.DefOf(m);
            if (!d.IsRefiner || d.RefineMix)
                continue;
            if (ConstructRefining.SetOf(c.Parts[m], d) is { } set)
            {
                if (IsOre(set.Input) && Slot(mats, ref n, set.Input) is var at and >= 0)
                    (take[at], asked[at]) = (take[at] + TakeRate(c, m, set.Input), true);
                continue;
            }
            foreach (var r in d.RefineChoices.Length > 0 ? d.RefineChoices : RefiningTable.Current.Recipes)
                if (r.Machine == d.RefineMachine && IsOre(r.Input) && Slot(mats, ref n, r.Input) is var at and >= 0)
                    take[at] += TakeRate(c, m, r.Input);
        }
    }

    internal static bool IsOre(byte material) => material != 0 && RecyclingTable.Current.NameOf(material).EndsWith(" ore", StringComparison.Ordinal);

    /// <summary>The material's place in a small table, added at the end if there is room (-1: full).</summary>
    internal static int Slot(Span<byte> mats, ref int n, byte material)
    {
        for (var k = 0; k < n; k++)
            if (mats[k] == material)
                return k;
        if (n >= mats.Length)
            return -1;
        mats[n] = material;
        return n++;
    }

    /// <summary>The wheel or drill that would make up <paramref name="short"/> units a second of an ore at the network's grade: "a 6 m wheel or a drill".</summary>
    public static string Remedy(float shortUnits, float unitsPerM3)
    {
        var m3 = shortUnits / MathF.Max(unitsPerM3, 1f);
        var d = MathF.Cbrt(m3 / 0.000374f); // (CutterDef.WheelRate inverted)
        var metres = Math.Clamp((int)MathF.Ceiling(d), 2, 58);
        return metres <= 28 ? $"add a {metres} m bucket wheel or a drill" : "add a wheel of Rim Arcs, or more rigs";
    }
}
