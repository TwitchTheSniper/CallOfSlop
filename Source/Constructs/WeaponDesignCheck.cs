using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A weapon design's numbers and checks (the Weapon Designer's panels, and <c>--weapon-design</c>): its blueprint built loose in a world of
/// its own by the game's own build rules (a part that won't go on, or meets another, refuses it), then read back: its guns' damage, rate,
/// load and reload as the gun step has them (<see cref="CGun"/>), the mass, and how far the works reach behind the plug, so how deep a
/// socket must be (in <see cref="ModuleSocketTable.DepthStep"/>s, at most <see cref="ModuleSocketTable.MostDepth"/>). About ten parts: run
/// on a change, never a frame. Fitting, feeding and firing it on a socket is <c>--weapon-check</c>'s (WeaponCheck.cs).
/// </summary>
public static class WeaponDesignCheck
{
    public readonly record struct GunLine(string Name, float Damage, float Rpm, int Mag, float Reload, bool Ready, string Problem);

    public sealed class Result
    {
        public string? Refused; // why it can't be built at all (null: it builds)
        public int Parts;
        public float Mass;
        public double Depth; // how deep its socket must be (m)
        public double MostDepth; // the deepest a socket of its size may be
        public string Tag = "";
        public readonly List<GunLine> Guns = [];
        public readonly List<(bool Ok, string Text)> Checks = [];
        public readonly List<string> Warnings = []; // (what a works may not make: the send still goes, the station says what it waits for)
        public bool Ok => Refused == null && Checks.TrueForAll(c => c.Ok);
    }

    public static Result Run(WeaponDesign d)
    {
        var res = new Result();
        if (d.Refusal() is { } why)
        {
            res.Refused = why;
            return res;
        }
        ConstructBuild.Blueprint bp;
        try
        {
            bp = ConstructBuild.ParseBlueprint(d.Text(0), $"{d.Name}.json");
        }
        catch (ConstructPartException e)
        {
            res.Refused = $"its blueprint doesn't read: {e.Message}";
            return res;
        }
        var world = new ConstructWorld { CreativeRecycling = true };
        var c = ConstructBuild.Build(world, bp, new Vector3(0, 0, 0), Quaternion.Identity, out var whyNot);
        if (c == null)
        {
            res.Refused = $"it doesn't build: {whyNot}";
            return res;
        }
        c.Dirty = true;
        c.Rebuild();
        res.Parts = c.PartCount;
        res.Mass = c.Mass;
        var plug = ConstructEdits.RootPlug(c);
        var mi = plug < 0 ? -1 : ModuleSockets.ModuleOfPart(c, plug);
        if (mi < 0)
        {
            res.Refused = "it reads as no module (no plug at its root)";
            return res;
        }
        var m = c.Modules[mi];
        var table = ModuleSocketTable.Current;
        res.Tag = ModuleSocketTable.TagNames[(int)m.Primary];
        res.Depth = MathF.Ceiling((-m.Min.Y + 0.1f) / table.DepthStep) * table.DepthStep; // (the plug's rest frame: its face at y 0, the works below; as WeaponCheck reads it)
        res.MostDepth = table.MostDepth(d.D);
        for (var k = 0; k < c.GunCount; k++)
        {
            ref readonly var g = ref c.Guns[k];
            var rpm = g.Interval > 0 ? 60f * World.TickRate / g.Interval : 0;
            res.Guns.Add(new GunLine(c.DefOf(g.Part).Name, g.Def == null ? 0 : (float)g.Def.Damage * Math.Max(1, g.Shots), rpm, g.Mag, g.ReloadTicks / (float)World.TickRate, g.Ready, g.Problem));
        }
        res.Checks.Add((m.Primary == ModTag.Turret, $"reads as a {res.Tag} module on a {d.D} m round plug"));
        res.Checks.Add((res.Depth <= res.MostDepth, res.Depth <= res.MostDepth
            ? $"its works reach {-m.Min.Y:0.00} m behind the plug: a socket {res.Depth:0.00} m deep holds it (at most {res.MostDepth:0.##} m)"
            : $"its works reach {-m.Min.Y:0.00} m behind the plug, past the deepest {d.D} m socket ({res.MostDepth:0.##} m)"));
        res.Checks.Add((c.GunCount == (d.Twin ? 2 : 1), $"{c.GunCount} gun(s) on the trunnion"));
        foreach (var g in res.Guns)
            if (g.Problem.Length > 0 && !g.Problem.Contains("feed", StringComparison.OrdinalIgnoreCase) && !g.Problem.Contains("magazine", StringComparison.OrdinalIgnoreCase))
                res.Checks.Add((false, $"the {g.Name}: {g.Problem}"));
        // Makeable: each kind of part has a maker on a works' machines (a press preset, a bake kit, a press chain), as a station's order
        // routes it (WorkOrders.CatalogueMaker); an Assembler's part is brought by hand, or made where an Assembler stands.
        var seen = new HashSet<int>();
        for (var i = 0; i < c.PartCount; i++)
        {
            var pd = c.DefOf(i);
            if (seen.Add(pd.Id) && !(BakeKits.Has(pd) && BakeKits.OffAssembler(pd)) && PressTable.Current.PresetKeyOf(pd) == null) // (WorkOrders.CatalogueMaker's rule: an oven's kit, a press's preset, else an Assembler's)
                res.Warnings.Add($"the {pd.Name} is an Assembler's part: no press or oven at a works makes it, so bring it to the station by hand");
        }
        if (!d.Loader)
            res.Checks.Add((true, "no autoloader: the guns reload at their own pace"));
        return res;
    }
}
