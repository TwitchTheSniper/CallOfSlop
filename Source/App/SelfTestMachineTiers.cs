using System.Numerics;

namespace CallOfSlop;

public static partial class SelfTest
{
    private static readonly string[] TierWords = ["", "", "Workshop ", "Industrial ", "Military ", "Plasma "];
    private static readonly float[] TierSizes = [0, 1, 1.25f, 1.5f, 2, 2.5f];

    /// <summary>A machine line's part at a tier ("Drill Module", 3: "Industrial Drill Module").</summary>
    private static string TierName(string line, int tier) => TierWords[tier] + line;

    /// <summary>
    /// The five tiers of the machine lines as data (the Smelter is a block machine: its squares, not tiers, set its rate, production.md "Refiners as block machines"): tier 1 keeps the old numbers, each step up is faster, holds more,
    /// is tougher, draws more and weighs more, and a unit costs less power; each is physically larger by its size, boxes, bins
    /// and work box together, with its sockets on the frame grid and a bit that reaches no further under the part; bins hold
    /// what their volume holds; the tiers look different, have no coplanar faces and the top one glows; the Tab inventory has them in order. The "minTier" table values, and bad ones refused.
    /// </summary>
    private static void MachineTierData(Action<bool, string> want)
    {
        (string Line, string Section, float Rate, float Power, float Mass)[] lines =
            [("Drill Module", "Drills", 10, 900, 200), ("Saw Module", "Saws", 12, 900, 260)];
        float RateOf(ConstructPartDef d) => d.IsGatherer ? d.GatherRate : d.RefineWork / (float)ConstructRefining.BaseWork;
        var cat = SandboxCatalogue.Make();
        foreach (var (line, section, rate, power, mass) in lines)
        {
            var t1 = ConstructParts.Need(line);
            want(RateOf(t1) == rate && t1.PowerDraw == power && t1.Mass == mass && t1.BulkCapacity == (line == "Drill Module" ? 20 : 400) && t1.ChuteLoad == ConstructRoutes.ChuteLoad, $"tier 1 of {line} changed ({RateOf(t1)}, {t1.PowerDraw} W, {t1.Mass} kg, {t1.BulkCapacity}, chute {t1.ChuteLoad})");
            var last = t1;
            var looks = new HashSet<string>();
            for (var tier = 1; tier <= ConstructParts.MaxTier; tier++)
            {
                var d = ConstructParts.Need(TierName(line, tier));
                want(d.Tier == tier && d.Group == "Production" && d.Section == section && d.IsGatherer == t1.IsGatherer && d.IsRefiner == t1.IsRefiner && d.RefineMachine == t1.RefineMachine && d.PhysicsOnly, $"{d.Name}: tier {d.Tier}, {d.Group}/{d.Section}");
                var big = d.IsRefiner; // (a building: multi-metre at every tier: BigMachineChecks has its size table)
                var size = big ? (d.BoundsMax.X - d.BoundsMin.X) / (t1.BoundsMax.X - t1.BoundsMin.X) : TierSizes[tier];
                bool Near(float a, float b) => MathF.Abs(a - b) < 0.02f;
                want(d.Sockets.Where(s => s.Name is "bottom" or "+x" or "-x" or "back").Select(s => (s.Name, s.Dir)).SequenceEqual(t1.Sockets.Where(s => s.Name is "bottom" or "+x" or "-x" or "back").Select(s => (s.Name, s.Dir))), $"{d.Name}: its sockets aren't tier 1's");
                want((tier == 1 && !big) || d.Sockets.All(s => Vector3.Max(Vector3.Abs(s.At * 4 - new Vector3(MathF.Round(s.At.X * 4), MathF.Round(s.At.Y * 4), MathF.Round(s.At.Z * 4))), Vector3.Zero).Length() < 0.001f), $"{d.Name}: a socket off the 0.25 m grid: {string.Join(", ", d.Sockets.Select(s => $"{s.Name} {s.At}"))}");
                want(d.Sockets.First(s => s.Name == "bottom").At == Vector3.Zero, $"{d.Name}'s bottom socket moved");
                var side = d.Sockets.First(s => s.Name == "+x").At.X;
                want(side >= (big ? d.BoundsMax.X - 0.03f : size * t1.Sockets.First(s => s.Name == "+x").At.X - 0.001f) && d.BoundsMax.X >= size * t1.BoundsMax.X - 0.02f && d.BoundsMin.Z <= size * t1.BoundsMin.Z + 0.02f, $"{d.Name} isn't {size} times as big ({d.BoundsMin} to {d.BoundsMax})");
                // Tiers have their own shapes: a tier's height is a range of its size (a building's width), and what hangs below the floor is the same at every tier.
                var (low, high) = TierHeights[line];
                var across = big ? d.BoundsMax.X - d.BoundsMin.X : size;
                want(d.BoundsMax.Y >= low * across - 0.02f && d.BoundsMax.Y <= high * across + 0.02f && MathF.Abs(d.BoundsMin.Y - t1.BoundsMin.Y) < 0.001f, $"{d.Name}'s height or reach under the part ({d.BoundsMin.Y} to {d.BoundsMax.Y})");
                var fill = d.FillMax - d.FillMin;
                var fill1 = t1.FillMax - t1.FillMin;
                var room = fill.X * fill.Y * fill.Z / (fill1.X * fill1.Y * fill1.Z);
                want(Near(fill.X / fill1.X, size) && (big || MathF.Abs(d.BulkCapacity / (float)t1.BulkCapacity / room - 1) < 0.15f), $"{d.Name}'s bin: {d.BulkCapacity} in {room:0.00} times tier 1's room");
                if (d.IsGatherer)
                    want(Near(d.WorkMax.Z / t1.WorkMax.Z, size) && Near(d.WorkMin.Y, t1.WorkMin.Y * (d.WorkMin.Y > 0 ? size : 1)), $"{d.Name}'s work box ({d.WorkMin} to {d.WorkMax})");
                else
                    want(Near(d.InFillMax.X / t1.InFillMax.X, size) && d.InCapacity == t1.InCapacity * d.BulkCapacity / t1.BulkCapacity, $"{d.Name}'s input ({d.InCapacity}, {d.InFillMin} to {d.InFillMax})");
                want(ZFight.Report(d.Name, ZFight.Boxes(d)).Count() == 0, $"{d.Name} has coplanar faces: {string.Join("; ", ZFight.Report(d.Name, ZFight.Boxes(d)))}");
                want(d.Name.All(c => c is >= ' ' and <= '~') && d.Description.Contains($"tier {tier} of {ConstructParts.MaxTier}"), $"{d.Name}'s text: \"{d.Description}\"");
                want(looks.Add(string.Join(",", d.Boxes.Select(b => b.Color))), $"{d.Name} looks like a lower tier");
                want(d.Boxes.Any(b => b.Glow) == (tier >= 3), $"{d.Name}'s glow");
                if (tier == 1)
                    continue;
                want(RateOf(d) > RateOf(last) && d.BulkCapacity > last.BulkCapacity && d.Health > last.Health && d.Armour > last.Armour && d.Mass > last.Mass && d.PowerDraw > last.PowerDraw && d.ChuteLoad > last.ChuteLoad,
                    $"{d.Name} isn't a step up from {last.Name} ({RateOf(d)} from {RateOf(last)}, {d.BulkCapacity} from {last.BulkCapacity}, {d.Health} hp, {d.Mass} kg, {d.PowerDraw} W)");
                want(d.PowerDraw / RateOf(d) < last.PowerDraw / RateOf(last), $"{d.Name}: power a unit doesn't fall ({d.PowerDraw / RateOf(d)} from {last.PowerDraw / RateOf(last)})");
                want(!d.IsRefiner || d.InCapacity > last.InCapacity, $"{d.Name}'s input ({d.InCapacity})");
                last = d;
            }
            var sec = cat.Parts.Sections.FirstOrDefault(s => s.Name == section);
            want(sec != null && cat.Parts.Groups[sec.Group].Name == "Production", $"no {section} section in Production");
            want(sec != null && sec.Items.Select(i => ConstructParts.All[i].Tier).SequenceEqual([1, 2, 3, 4, 5]), $"the {section} section isn't in tier order: {(sec == null ? "" : string.Join(", ", sec.Items.Select(i => ConstructParts.All[i].Name)))}");
        }
        // The Smelter: one Core, tier 1, with its Hearth Blocks and Casting Beds beside it in the Smelters section, and no tier names left.
        var smelter = ConstructParts.Need("Smelter");
        want(smelter is { Tier: 1, BlockSquares: true, IsRefiner: true, RefineMachine: "smelter" } && ConstructParts.Find("Workshop Smelter") == smelter && ConstructParts.Find("Plasma Smelter") == smelter, $"the Smelter Core: tier {smelter.Tier}, squares {smelter.BlockSquares}");
        var smelters = cat.Parts.Sections.FirstOrDefault(s => s.Name == "Smelters");
        want(smelters != null && smelters.Items.Select(i => ConstructParts.All[i].Name).Order().SequenceEqual(["Casting Bed", "Hearth Block", "Smelter"]), $"the Smelters section: {(smelters == null ? "" : string.Join(", ", smelters.Items.Select(i => ConstructParts.All[i].Name)))}");
        // The Sawmill too (2026-11-24): one Core at tier 1's numbers (x1 is 4 planks a second), its Saw Blocks and Plank Stackers in the Sawmills section.
        var sawmill = ConstructParts.Need("Sawmill");
        want(sawmill is { Tier: 1, BlockSquares: true, IsRefiner: true, RefineMachine: "sawmill", PowerDraw: 1800, Mass: 1500 } && ConstructParts.Find("Workshop Sawmill") == sawmill && ConstructParts.Find("Plasma Sawmill") == sawmill,
            $"the Sawmill Core: tier {sawmill.Tier}, squares {sawmill.BlockSquares}, {sawmill.PowerDraw} W, {sawmill.Mass} kg");
        var sawmills = cat.Parts.Sections.FirstOrDefault(s => s.Name == "Sawmills");
        want(sawmills != null && sawmills.Items.Select(i => ConstructParts.All[i].Name).Order().SequenceEqual(["Plank Stacker", "Saw Block", "Sawmill"]), $"the Sawmills section: {(sawmills == null ? "" : string.Join(", ", sawmills.Items.Select(i => ConstructParts.All[i].Name)))}");
        // The file's tier and the gate's values.
        var drillFile = File.ReadAllText(Path.Combine(ConstructParts.Folder, "Gathering", "DrillModuleT3.json"));
        foreach (var (from, to, why) in ((string, string, string)[])[("\"tier\": 3", "\"tier\": 6", "tier"), ("\"tier\": 3", "\"tier\": 0", "tier"), ("\"chuteLoad\": 40", "\"chuteLoad\": 5", "chuteLoad")])
            try
            {
                ConstructParts.Parse(drillFile.Replace(from, to), "bad.json");
                want(false, $"a part with {to} wasn't refused");
            }
            catch (ConstructPartException ex)
            {
                want(ex.Message.Contains(why), $"a part with {to}: \"{ex.Message}\"");
            }
        var table = ResourceTable.Current;
        foreach (var (kind, min) in ((string, int)[])[("forest", 1), ("iron vein", 1), ("stone seam", 1), ("sand bed", 1), ("copper vein", 2), ("gold vein", 3)])
            want(table.IndexOf(kind) >= 0 && table.Kinds[table.IndexOf(kind)].MinTier == min, $"{kind}'s minTier isn't {min}");
        var head = "{\"format\":\"" + ResourceTable.Format + "\",\"kinds\":[{\"name\":\"x\",\"material\":\"gold ore\",\"layer\":\"underground\",\"cell\":99,\"chance\":1,\"radius\":[8,9],\"aspect\":[1,1],\"body\":{\"family\":\"veins\",\"dip\":[70,80],\"thickness\":[1,2],\"cover\":[0,4],\"grade\":[0.2,0.3],\"depth\":[40,60]}";
        want(ResourceTable.Parse(head + ",\"minTier\":4}]}") is { Problem.Length: 0 } good && good.Kinds[0].MinTier == 4, "a good minTier wasn't read");
        want(ResourceTable.Parse(head + ",\"minTier\":6}]}").Problem.Contains("minTier"), "a minTier of 6 wasn't refused");
        var recipe = "{\"format\": \"call-of-slop-refining/1\", \"recipes\": [{\"machine\": \"smelter\", \"input\": \"sand\", \"unitsIn\": 2, \"output\": \"glass\", \"unitsOut\": 1, \"seconds\": 1";
        want(RefiningTable.Parse(recipe + ", \"minTier\": 3}]}") is { Problem.Length: 0, Recipes: [{ MinTier: 3 }] }, "a recipe's minTier wasn't read");
        want(RefiningTable.Parse(recipe + ", \"minTier\": 9}]}").Problem.Contains("minTier"), "a recipe's minTier of 9 wasn't refused");
        var refining = RefiningTable.Current;
        var names = RecyclingTable.Current;
        // A bare Smelter Core smelts every ore (no gates since it became a block machine); the saved recipe indices of the old order still load (ConstructRefining).
        want(refining.Find("smelter", names.IdOf("iron ore"))?.MinTier == 1 && refining.Find("smelter", names.IdOf("sand"))?.MinTier == 1 && refining.Find("sawmill", names.IdOf("wood"))?.MinTier == 1
            && refining.Find("smelter", names.IdOf("copper ore"))?.MinTier == 1 && refining.Find("smelter", names.IdOf("gold ore"))?.MinTier == 1, "the recipes' minTier");
        want(refining.Takes("smelter", 1) == refining.Takes("smelter") && refining.Takes("smelter").Contains("copper ore") && refining.Takes("smelter").Contains("gold ore"), $"what a tier takes: \"{refining.Takes("smelter", 1)}\"");
    }

    /// <summary>A line's height as a share of its size (a module's size, a building's width): the shortest and tallest shape a tier may have. A drill's top is its shaft socket.</summary>
    private static readonly Dictionary<string, (float Low, float High)> TierHeights = new()
    {
        ["Drill Module"] = (1, 1), ["Saw Module"] = (0.6f, 0.82f)
    };

    /// <summary>
    /// "Machine tier looks": a player tells a machine's line and tier apart at a glance. Every tier of a line differs from every other in colour
    /// and in solid shape, and every tier keeps the line's signature (a drill's bit under a tower, a saw's blade bar and bin, a mill's beds and blade, an assembler's posts and arm; the Smelter and the Foundry are block machines, whose
    /// Cores, blocks and end pieces are checked for theirs: a hopper over a glowing hearth, a stub stack alone and charge doors merged, a low bed; mixer
    /// hoppers over a sight glass, a crucible alone that tips over a pit, a low Mould Line). Details are looks only: the file says "collider": "boxes", and none covers a
    /// socket, a port, a bin, a slot, the aisle or the assembler's open front, or strays from the machine. A line's aisle stays walkable across the machine.
    /// </summary>
    private static void CheckMachineTierLooks()
    {
        // "collider": "boxes": a machine's wedge and cylinder details stay looks (ConstructHulls), its solid boxes collide.
        var machines = ConstructParts.All.Where(d => d.ColliderBoxes).ToList();
        if (machines.Count < 30 || machines.Any(d => ConstructHulls.Of(d).Length > 0))
            Fail($"machine tier looks: {machines.Count} machines say \"collider\": \"boxes\", {machines.Count(d => ConstructHulls.Of(d).Length > 0)} got hulls");

        void Want(bool ok, string what)
        {
            if (!ok)
                Fail($"machine tier looks: {what}");
        }
        static bool Over(Vector3 aMin, Vector3 aMax, Vector3 bMin, Vector3 bMax) =>
            aMin.X < bMax.X && aMax.X > bMin.X && aMin.Y < bMax.Y && aMax.Y > bMin.Y && aMin.Z < bMax.Z && aMax.Z > bMin.Z;
        // "front" turns a shape in its box: the mesh still fills the box, and the front end points that way.
        var turned = ConstructParts.Parse("{\"format\":\"" + ConstructParts.Format + "\",\"name\":\"t\",\"role\":\"frame\",\"tool\":\"wrench\",\"mass\":1,\"health\":1,\"boxes\":[{\"min\":[0,0,0],\"max\":[1,1,1]},{\"min\":[0,0,0],\"max\":[0.2,0.4,0.8],\"detail\":true,\"shape\":\"wedge\",\"front\":\"+y\",\"taper\":[0,0]}],\"sockets\":[{\"at\":[0,0,0],\"dir\":\"-y\"}]}", "t.json");
        var wedge = turned.Boxes[1];
        var (tip, far) = (Vector3.Zero, Vector3.Zero);
        var mesh = PartShapes.Mesh(wedge.Shape);
        var model = wedge.Model(0, wedge.Center);
        for (var k = 0; k < mesh.Length; k += 6)
        {
            var at = Vector3.Transform(new Vector3(mesh[k], mesh[k + 1], mesh[k + 2]), model);
            tip = at.Y > tip.Y ? at : tip;
            far = Vector3.Max(far, at);
        }
        Want(Vector3.Distance(far, new Vector3(0.2f, 0.4f, 0.8f)) < 1e-3f && Vector3.Distance(tip, new Vector3(0.1f, 0.4f, 0.4f)) < 1e-3f, $"a wedge with \"front\": \"+y\": reaches {far}, its tip at {tip}");
        try
        {
            ConstructParts.Parse("{\"format\":\"" + ConstructParts.Format + "\",\"name\":\"t\",\"role\":\"frame\",\"tool\":\"wrench\",\"mass\":1,\"health\":1,\"boxes\":[{\"min\":[0,0,0],\"max\":[1,1,1],\"front\":\"+y\"}],\"sockets\":[{\"at\":[0,0,0],\"dir\":\"-y\"}]}", "t.json");
            Want(false, "\"front\" on a plain box wasn't refused");
        }
        catch (ConstructPartException ex)
        {
            Want(ex.Message.Contains("front"), $"\"front\" on a plain box: {ex.Message}");
        }

        var report = "";
        var least = 1f;
        foreach (var line in (string[])["Drill Module", "Saw Module", "Sawmill", "Smelter", "Foundry"])
        {
            var shapes = new List<(string Name, bool[] Cells, Vector3 Colour)>();
            var counts = new List<string>();
            string[] members = line switch // (a block machine: its Core and blocks, no tiers)
            {
                "Smelter" => ["Smelter", "Hearth Block", "Casting Bed"],
                "Foundry" => ["Foundry", "Crucible Block", "Mould Line"],
                "Sawmill" => ["Sawmill", "Saw Block", "Plank Stacker"],
                _ => [.. Enumerable.Range(1, ConstructParts.MaxTier).Select(t => TierName(line, t))],
            };
            foreach (var member in members)
            {
                var d = ConstructParts.Need(member);
                var boxes = d.Boxes;
                var size = d.IsGatherer ? TierSizes[d.Tier] : d.BoundsMax.X - d.BoundsMin.X;
                var solids = boxes[..d.SolidBoxes];
                var details = boxes[d.SolidBoxes..];
                var hidden = solids.Where(b => b.Hidden).ToArray();
                var looks = details.Where(b => !hidden.Any(o => o.Center == b.Center && o.Half == b.Half)).ToArray(); // (a shape over a hidden solid box is the body itself)
                counts.Add($"{boxes.Length}/{boxes.Count(b => !b.Hidden)}");
                Want(boxes.Length <= ConstructParts.MaxBoxes, $"{d.Name} has {boxes.Length} boxes");
                Want(details.Length >= 3, $"{d.Name} has only {details.Length} details");
                var file = Directory.GetFiles(ConstructParts.Folder, d.File, SearchOption.AllDirectories).FirstOrDefault();
                Want(file != null && File.ReadAllText(file).Contains("\"collider\": \"boxes\""), $"{d.Name}: its shapes could become colliders: no \"collider\": \"boxes\" in {d.File}");

                // Details stay clear of what a player uses, and near the machine.
                foreach (var (name, at, dir) in d.Sockets.Where(s => s.Name != "bottom").Select(s => (s.Name, s.At, ConstructParts.DirVector(s.Dir))).Concat(d.NamedPorts.Where(p => p.Type == RouteType.Chute).Select(p => (p.Name, p.At, Vector3.Zero))))
                {
                    var spot = at + dir * 0.03f;
                    foreach (var b in looks)
                        Want(b.BySeams || !Over(spot - new Vector3(0.02f), spot + new Vector3(0.02f), b.Center - b.Half, b.Center + b.Half), $"{d.Name}: a detail ({b.Center}) covers its {name}"); // (a block's face dressing goes when a block is welded there)
                }
                (Vector3 Min, Vector3 Max, string Name)[] rooms = [(d.FillMin, d.FillMax, "bin"), (d.InFillMin, d.InFillMax, "input"), .. d.Slots.Select(s => (s.Min, s.Max, "tray"))];
                foreach (var (mn, mx, name) in rooms)
                    if (mx.X > mn.X)
                        foreach (var b in looks)
                            Want(!Over(mn + new Vector3(0.01f), mx - new Vector3(0.01f), b.Center - b.Half, b.Center + b.Half), $"{d.Name}: a detail ({b.Center}) stands in its {name}");
                var margin = new Vector3(0.1f * size);
                foreach (var b in details.Where(b => !b.Alone)) // (a lone Hearth Block's stub stack rises 2 m over it, as a square's drawn stack does)
                    Want(Vector3.Min(b.Center - b.Half, d.BoundsMin - margin) == d.BoundsMin - margin && Vector3.Max(b.Center + b.Half, d.BoundsMax + margin) == d.BoundsMax + margin, $"{d.Name}: a detail ({b.Center}) strays from the machine");

                // The line's signature.
                bool Solid(Vector3 mn, Vector3 mx) => solids.Any(b => Over(mn * size, mx * size, b.Center - b.Half, b.Center + b.Half));
                switch (line)
                {
                    case "Drill Module":
                        Want(solids.Any(b => b.Center.X == 0 && b.Center.Y - b.Half.Y <= -1.19f && b.Center.Y + b.Half.Y >= -0.31f && MathF.Abs(b.Center.Z - 0.68f * size) < 0.01f), $"{d.Name} has no bit");
                        Want(Solid(new Vector3(-0.17f, 0.4f, 0.48f), new Vector3(0.17f, 0.6f, 0.9f)) && Solid(new Vector3(-0.17f, -0.2f, 0.48f), new Vector3(0.17f, 0.2f, 0.9f)), $"{d.Name} has no tower over its bit");
                        break;
                    case "Saw Module":
                        Want(solids.Any(b => b.Half.X >= 0.49f * size && b.Center.Z >= 1.1f * size), $"{d.Name} has no blade bar");
                        Want(details.Length > 0 && Solid(new Vector3(-0.5f, 0.1f, -0.5f), new Vector3(0.5f, 0.3f, -0.44f)) && Solid(new Vector3(0.44f, 0.1f, -0.4f), new Vector3(0.5f, 0.3f, 0.4f)), $"{d.Name} has no bin walls");
                        break;
                    case "Sawmill":
                        // The Core's log bunker on top (its input) under a cyclone tower, a Saw Block's own band mill alone (a wheel that spins,
                        // a carriage that strokes), a Plank Stacker low.
                        if (d.BlockSquares)
                            Want(d.InFillMin.Y >= SawmillWorks.BlockTop && d.BoundsMax.Y >= SawmillWorks.CycloneTop - 0.05f, $"{d.Name} has no log bunker on top or no cyclone ({d.InFillMin.Y}, {d.BoundsMax.Y} m)");
                        else if (d.Name == "Saw Block")
                            Want(boxes.Any(b => b.Alone && b.Work == BoxWork.Spin) && boxes.Any(b => b.Alone && b.Work == BoxWork.Stroke) && solids.All(b => b.Center.Y + b.Half.Y <= SawmillWorks.BlockTop + 0.01f), $"{d.Name} has no band wheel or carriage alone, or its block stands over {SawmillWorks.BlockTop} m");
                        else
                            Want(solids.All(b => b.Center.Y - b.Half.Y < SawmillWorks.StackerTop) && d.BoundsMax.Y <= 1.4f, $"{d.Name} stands {d.BoundsMax.Y} m tall");
                        break;
                    case "Smelter":
                        // The Core's hopper on top with a glowing hearth on its front, a Hearth Block's stub stack alone and charge doors merged, a Casting Bed low.
                        if (d.BlockSquares)
                            Want(d.InFillMin.Y >= d.BoundsMax.Y - 0.8f && details.Any(b => b.Work == BoxWork.Glow && b.Center.Z < 0), $"{d.Name} has no hopper on top or no hearth on its front");
                        else if (d.Name == "Hearth Block")
                            Want(boxes.Any(b => b.Alone && b.Center.Y > SmelterWorks.HearthTop + 1) && boxes.Any(b => b.MergedOnly && b.Work == BoxWork.Glow), $"{d.Name} has no stub stack alone or no charge doors merged");
                        else
                            Want(d.BoundsMax.Y <= 0.5f, $"{d.Name} stands {d.BoundsMax.Y} m tall");
                        break;
                    case "Foundry":
                        // The Core's mixer hoppers on top with a sight glass on its front, a Crucible Block's own crucible alone that tips on its
                        // trunnions (hinge) over a pit, a Mould Line low.
                        if (d.BlockSquares)
                            Want(d.InFillMin.Y >= d.BoundsMax.Y - 0.8f && details.Any(b => b.Work == BoxWork.Glow && b.Center.Z < 0), $"{d.Name} has no hoppers on top or no sight glass on its front");
                        else if (d.Name == "Crucible Block")
                            Want(boxes.Any(b => b.Alone && b.Work == BoxWork.Hinge && b.Center.Y > FoundryWorks.PitTop) && solids.All(b => b.Center.Y + b.Half.Y <= FoundryWorks.PitTop + 0.01f), $"{d.Name} has no crucible alone, or its pit frame stands over {FoundryWorks.PitTop} m");
                        else
                            Want(d.BoundsMax.Y <= FoundryWorks.MouldTop + 0.1f, $"{d.Name} stands {d.BoundsMax.Y} m tall");
                        break;
                    default:
                        foreach (var (x, z) in ((float, float)[])[(-0.48f, -0.48f), (0.48f, -0.48f), (-0.48f, 0.48f), (0.48f, 0.48f)])
                            Want(Solid(new Vector3(x - 0.02f, 0.3f, z - 0.02f), new Vector3(x + 0.02f, 0.5f, z + 0.02f)), $"{d.Name} has no post at {x}, {z}");
                        Want(Solid(new Vector3(-0.05f, 0.65f, -0.05f), new Vector3(0.05f, 0.75f, 0.05f)), $"{d.Name} has no arm over its tray");
                        Vector3 outMin = new Vector3(-0.44f, 0.05f, 0.47f) * size, outMax = new Vector3(0.44f, 0.55f, 0.6f) * size;
                        Want(!boxes.Any(b => !b.Hidden && Over(outMin, outMax, b.Center - b.Half, b.Center + b.Half)), $"{d.Name}'s open front is blocked");
                        break;
                }

                // Its shape and its colour, in cells of its own size, so a bigger tier isn't a different shape for being bigger.
                const int Cells = 16;
                var cells = new bool[Cells * Cells * Cells];
                var span = d.BoundsMax - d.BoundsMin;
                for (var i = 0; i < cells.Length; i++)
                {
                    var q = d.BoundsMin + new Vector3((i % Cells + 0.5f) / Cells * span.X, (i / Cells % Cells + 0.5f) / Cells * size * 1.5f - (d.BoundsMin.Y < 0 ? 1.2f : 0), (i / (Cells * Cells) + 0.5f) / Cells * span.Z);
                    cells[i] = solids.Any(b => Vector3.Abs(q - b.Center) is var o && o.X <= b.Half.X && o.Y <= b.Half.Y && o.Z <= b.Half.Z);
                }
                var colour = Vector3.Zero;
                var weight = 0f;
                foreach (var b in boxes)
                    if (!b.Hidden)
                    {
                        var area = b.Half.X * b.Half.Y + b.Half.Y * b.Half.Z + b.Half.X * b.Half.Z;
                        colour += b.Color * area;
                        weight += area;
                    }
                colour /= weight;
                foreach (var (name, other, tone) in line is "Smelter" or "Foundry" or "Sawmill" ? [] : shapes) // (a Core and its blocks differ by what they are, not by tier)
                {
                    int both = 0, any = 0;
                    for (var i = 0; i < cells.Length; i++)
                    {
                        both += cells[i] && other[i] ? 1 : 0;
                        any += cells[i] || other[i] ? 1 : 0;
                    }
                    var same = both / (float)Math.Max(any, 1);
                    Want(same < 0.8f, $"{d.Name} has {name}'s shape ({same:0.00} of it in common)");
                    least = MathF.Min(least, 1 - same);
                    Want(Vector3.Distance(colour, tone) > 0.05f, $"{d.Name} has {name}'s colours ({colour} and {tone})");
                }
                shapes.Add((d.Name, cells, colour));
            }
            report += $"{line} {string.Join(" ", counts)}; ";
        }
        Line($"machine tier looks: boxes/drawn {report}shapes differ by at least {least:0.00}");
    }

    /// <summary>
    /// Every tier of Drill and Saw Module through the real step, in survival on a battery, at its own rate and drawing its
    /// power; the gate: a drill below a deposit's minTier takes nothing and the look line says why and still points to one
    /// it can work; a fast module never takes more than its bin has room for.
    /// </summary>
    private static void GatherTiers(Map yard, Action<bool, string> want)
    {
        var keep = yard.Sandbox!.Resources;
        var keepTable = ResourceTable.Current;
        yard.Sandbox.Resources = new SandboxResources
        {
            Generate = false,
            Deposits = [new SandboxDeposit("iron vein", -20, -20, 7, 1, 0), new SandboxDeposit("copper vein", 20, -20, 7, 1, 0), new SandboxDeposit("gold vein", 20, 20, 7, 1, 0), new SandboxDeposit("forest", -20, 20, 22, 1, 0)],
        };
        yard.DropResources();
        yard.RestoreProps();
        World.SetMap(yard);
        try
        {
            var f = yard.Resources!;
            var w = new ConstructWorld { Resources = f, CreativeRecycling = false };
            var q = World.Query;
            void Run(float seconds)
            {
                for (var t = 0; t < seconds * World.TickRate; t++)
                    w.Step(q, World.TickDt);
            }
            var names = RecyclingTable.Current;
            var ore = names.IdOf("iron ore");
            Vector3 On(float x, float z) => new(x, f.Ground(x, z) - 0.3f, z);
            var trees = Trunks(f, yard);
            var report = "";
            for (var tier = 1; tier <= ConstructParts.MaxTier; tier++)
            {
                var drillName = TierName("Drill Module", tier);
                if (ModRig(w, drillName, On(-20 + tier, -20), out _) is not { } rig)
                {
                    want(false, $"no rig for the {drillName}");
                    continue;
                }
                var st = w.StoreOf(rig, 0)!;
                var d = rig.DefOf(0);
                const float span = 1.5f;
                var left = f.LeftAt(-20 + tier, -20);
                Run(span);
                var low = d.GatherRate * (span - 0.15f);
                var high = d.GatherRate * (span + 0.05f);
                want(st.Busy && st.Material == ore && st.Amount >= low && st.Amount <= high, $"the {drillName} made {st.Amount} in {span} s at {d.GatherRate}/s (busy {st.Busy}, {names.NameOf(st.Material)})");
                want(left - f.LeftAt(-20 + tier, -20) == st.Amount, $"the {drillName}: the deposit lost {left - f.LeftAt(-20 + tier, -20)}, the bin holds {st.Amount}");
                want(rig.PowerUse >= d.PowerDraw, $"the {drillName} draws {rig.PowerUse} W, want at least {d.PowerDraw}");
                // A step never takes more than the bin has room for.
                st.Amount = d.BulkCapacity - 1;
                left = f.LeftAt(-20 + tier, -20);
                Run(0.5f);
                want(st.Amount == d.BulkCapacity && left - f.LeftAt(-20 + tier, -20) == 1 && !st.Busy, $"the {drillName} next to full: {st.Amount}/{d.BulkCapacity}, took {left - f.LeftAt(-20 + tier, -20)}");
                w.Remove(rig);

                var sawName = TierName("Saw Module", tier);
                var tree = trees[tier * 3];
                if (ModRig(w, sawName, new Vector3(tree.T.X, f.Ground(tree.T.X, tree.T.Z) + 1.5f, tree.T.Z), out _) is not { } mill)
                {
                    want(false, $"no rig for the {sawName}");
                    continue;
                }
                var sawStore = w.StoreOf(mill, 0)!;
                var sd = mill.DefOf(0);
                var whole = ResourceTable.Current.Kinds.Find(k => k.Surface)!.Units;
                var ticks = 0;
                for (; ticks < 700 && !f.IsFelled(tree.Key); ticks++)
                    w.Step(q, World.TickDt);
                var seconds = ticks / (float)World.TickRate;
                var fell = whole / sd.GatherRate;
                want(f.IsFelled(tree.Key) && sawStore.Amount == whole && seconds >= fell - 0.1f && seconds <= fell + 0.25f, $"the {sawName} felled a {whole} wood tree in {seconds:0.00} s, want {fell:0.00} (bin {sawStore.Amount})");
                report += $"{d.GatherRate}+{sd.GatherRate}/s ";
                w.Remove(mill);
            }
            Line($"machine tiers: drills+saws at {report}");

            // ---- The gate: copper asks for tier 2, gold for tier 3, on the server and on the look line.
            w.CreativeRecycling = true; // (no battery needed here)
            void Gate(string drill, float x, float z, bool works, string material, string? says)
            {
                var c = GatherBody(w, drill, On(x, z));
                var st = w.StoreOf(c, 0)!;
                for (var t = 0; t < World.TickRate; t++)
                    ConstructGatherer.Step(w);
                st.Version++;
                var look = Program.GathererLook(c.DefOf(0), st, new ConstructHit { Body = c, Part = 0 });
                if (works)
                    want(st.Busy && st.Amount > 0 && st.Material == names.IdOf(material) && look.Contains("drilling"), $"the {drill} over {material}: {st.Amount}, \"{look}\"");
                else
                {
                    want(!st.Busy && st.Amount == 0, $"the {drill} worked over {material} ({st.Amount})");
                    want(look.Contains(says!) && look.All(ch => ch is >= ' ' and <= '~'), $"the {drill} over {material} says \"{look}\", want \"{says}\"");
                    want(look.Contains("nearest deposit: iron vein") || drill != "Drill Module", $"the hint should point to what it can work: \"{look}\"");
                }
                w.Remove(c);
            }
            Gate("Drill Module", 20, -20, false, "copper ore", "copper vein needs a tier 2 drill");
            Gate("Workshop Drill Module", 21, -20, true, "copper ore", null);
            Gate("Drill Module", 20, 20, false, "gold ore", "gold vein needs a tier 3 drill");
            Gate("Workshop Drill Module", 20, 20, false, "gold ore", "gold vein needs a tier 3 drill");
            Gate("Industrial Drill Module", 21, 20, true, "gold ore", null);
            Gate("Plasma Drill Module", 19, 20, true, "gold ore", null);
            want(f.NearestUnderground(19, -19, 1).Contains("iron vein") && f.NearestUnderground(19, -19, 2).Contains("copper vein"), $"the hint by tier: \"{f.NearestUnderground(19, -19, 1)}\"; \"{f.NearestUnderground(19, -19, 2)}\"");

            // Trees can ask for a tier too.
            ResourceTable.Use(ResourceTable.Parse(GatedForest));
            var tall = new SandboxResources { Generate = false, Deposits = [new SandboxDeposit("forest", -20, 20, 22, 1, 0)] };
            var gated = new ResourceField(yard, ResourceTable.Current, tall);
            var (tx, tz) = (trees[0].T.X, trees[0].T.Z);
            var ow = new ConstructWorld { Resources = gated, CreativeRecycling = true };
            var low2 = GatherBody(ow, "Workshop Saw Module", new Vector3(tx, gated.Ground(tx, tz) + 1.5f, tz));
            for (var t = 0; t < World.TickRate; t++)
                ConstructGatherer.Step(ow);
            want(ow.StoreOf(low2, 0)!.Amount == 0, "a saw below the forest's minTier cut it");
            ow.Remove(low2);
            var high2 = GatherBody(ow, "Industrial Saw Module", new Vector3(tx, gated.Ground(tx, tz) + 1.5f, tz));
            for (var t = 0; t < World.TickRate; t++)
                ConstructGatherer.Step(ow);
            want(ow.StoreOf(high2, 0)!.Amount > 0, "a saw at the forest's minTier didn't cut it");
        }
        finally
        {
            ResourceTable.Use(keepTable);
            yard.Sandbox.Resources = keep;
            yard.DropResources();
            yard.RestoreProps();
        }
    }

    private const string GatedForest = "{\"format\":\"" + ResourceTable.Format + "\",\"kinds\":[{\"name\":\"forest\",\"material\":\"wood\",\"layer\":\"surface\",\"minTier\":3,\"cell\":240,\"chance\":0.75,\"radius\":[55,105],\"aspect\":[0.6,1.0],\"units\":60}]}";

    /// <summary>
    /// A Smelting Station with a machine of a line and tier in place of the Smelter: on a row of slabs, with its bins on the first one clear of it
    /// within a chute segment. <paramref name="square"/> Hearth Blocks' side (1 or 2) go on a Smelter Core's +x side as one square: the Core then
    /// stands on the middle slab, its square over the third, and the bins are on the first.
    /// </summary>
    /// <summary>A block machine's block (a Smelter's Hearth Block, a Sawmill's Saw Block).</summary>
    private static string BlockOf(string machine) => ConstructParts.Need(machine).RefineMachine == "sawmill" ? "Saw Block" : "Hearth Block";

    private static Construct? TierStation(ConstructWorld w, string machine, Vector3 spot, Action<bool, string> want, int square = 0)
    {
        var (host, slab) = square > 0 ? (1, 0) : (0, ConstructParts.Need(machine).BoundsMax.X > 3.01f ? 2 : 1);
        var block = BlockOf(machine);
        // Step 7 on the Core's +x, then along +x; a 2 x 2's second row on +z (steps 7 to 10: (1, 0), (2, 0), (1, 1), (2, 1)).
        var blocks = square switch
        {
            1 => $$""", { "part": "{{block}}", "on": 3, "socket": "+x", "by": "-x" }""",
            2 => $$""", { "part": "{{block}}", "on": 3, "socket": "+x", "by": "-x" }, { "part": "{{block}}", "on": 7, "socket": "+x", "by": "-x" }, { "part": "{{block}}", "on": 7, "socket": "+z", "by": "-z" }, { "part": "{{block}}", "on": 9, "socket": "+x", "by": "-x" }""",
            _ => "",
        };
        var bp = ConstructBuild.ParseBlueprint($$"""
            { "format": "call-of-slop-construct-blueprint/1", "name": "Tier Station", "steps": [
              { "part": "Concrete Foundation 4x4 m" },
              { "part": "Concrete Foundation 4x4 m", "on": 0, "socket": "r7", "by": "l7" },
              { "part": "Concrete Foundation 4x4 m", "on": 1, "socket": "r7", "by": "l7" },
              { "part": "{{machine}}", "on": {{host}}, "socket": "t7_7", "by": "bottom" },
              { "part": "Materials Bin", "on": {{slab}}, "socket": "t7_0", "by": "bottom" },
              { "part": "Materials Bin", "on": {{slab}}, "socket": "t7_15", "by": "bottom" },
              { "part": "Battery", "on": {{slab}}, "socket": "t15_8", "by": "-y" }{{blocks}}
            ], "links": [ { "type": "chute", "from": 4, "to": 3, "toPort": "Chute in" }, { "type": "chute", "from": 3, "to": 5, "fromPort": "Chute out" } ] }
            """, "tier-station.json");
        var c = ConstructBuild.BuildOnGround(w, bp, ConstructWorld.Ground(World.Query, spot.X, spot.Z), 0, out var why);
        want(c != null && c.PartCount == 7 + square * square, $"a station with the {machine} and a {square} x {square}: {why} ({c?.PartCount} parts)");
        if (c != null)
            c.Owner = 255;
        return c;
    }

    /// <summary>
    /// The Smelter and the Sawmill, each bare and with a 1 x 1 and a 2 x 2 of its blocks (Hearth Blocks, Saw Blocks), through a real station in survival: a chute
    /// feeds it, it makes batches at its speed (the Core's: x1, x2.25, x7) and draws its power, chutes carry a bigger machine's bigger load; a
    /// step allocates nothing, even finishing several batches. A wrecked block keeps its square and adds nothing until mended. A bare
    /// Smelter Core takes every ore (no gates since it became a block machine): copper and gold by chute and by F. Tier 3 does gold.
    /// </summary>
    private static void RefiningTiers(Map yard, Action<bool, string> want)
    {
        yard.RestoreProps();
        World.SetMap(yard);
        var names = RecyclingTable.Current;
        var table = RefiningTable.Current;
        var w = new ConstructWorld { CreativeRecycling = false };
        var q = World.Query;
        void Run(float seconds)
        {
            for (var t = 0; t < seconds * World.TickRate; t++)
                w.Step(q, World.TickDt);
        }
        if (OpenSpot(w) is not { } spot)
        {
            want(false, "no open spot for the tier stations");
            return;
        }
        byte ore = names.IdOf("iron ore"), metal = names.IdOf("metal"), wood = names.IdOf("wood"), planks = names.IdOf("planks"), copper = names.IdOf("copper ore"), goldOre = names.IdOf("gold ore"), gold = names.IdOf("gold");
        var report = "";
        TierShapes(yard, want);
        TierOnVehicle(want);
        yard.RestoreProps();
        World.SetMap(yard);
        foreach (var (line, input, output, machine) in ((string, byte, byte, string)[])[("Smelter", ore, metal, "smelter"), ("Sawmill", wood, planks, "sawmill")])
            for (var tier = 1; tier <= 3; tier++)
            {
                var square = tier - 1; // (a block machine: bare, a 1 x 1, a 2 x 2)
                var name = line;
                var what = square > 0 ? $"{name} with a {square} x {square}" : name;
                if (TierStation(w, name, spot, want, square) is not { } c)
                    continue;
                var si = PartNamed(c, name);
                var binIn = PartNamed(c, "Materials Bin");
                var binOut = PartNamed(c, "Materials Bin", 1);
                CStore st = w.StoreOf(c, si)!, sIn = w.StoreOf(c, binIn)!, sOut = w.StoreOf(c, binOut)!;
                var d = c.DefOf(si);
                var size = ConstructRefining.RefineOf(c, si);
                var rate = square switch { 1 => 2.25f, 2 => 7f, _ => 1f };
                want(size.Rate == rate && size.Shares == 1 + square * square, $"the {what}: x{size.Rate} on {size.Shares} shares, want x{rate}");
                var recipe = table.Find(machine, input)!;
                // The chute's load follows the machine at its end.
                w.Deposit(c, binIn, Math.Min(ConstructParts.Need("Materials Bin").BulkCapacity, size.Load * 2), input);
                var moved = sIn.Amount;
                for (var t = 0; t < 1.1f * World.TickRate && sIn.Amount == moved; t++)
                    w.Step(q, World.TickDt);
                want(moved - sIn.Amount == Math.Min(size.Load, moved), $"a chute into the {what} moved {moved - sIn.Amount}, want {size.Load}");
                // The rate: the input full, the output kept clear by its chute.
                w.Feed(c, si, size.In, input);
                const float span = 2f;
                Run(0.1f);
                var from = st.Amount + sOut.Amount;
                Run(span);
                var perSecond = (st.Amount + sOut.Amount - from) / span;
                var wanted = recipe.UnitsOut / recipe.Seconds * (size.Work / (float)ConstructRefining.BaseWork);
                want(st.Busy && st.InMaterial == input && MathF.Abs(perSecond - wanted) <= MathF.Max(1f, wanted * 0.06f), $"the {what} made {perSecond:0.0}/s, want {wanted:0.0}/s (busy {st.Busy}, {st.InAmount}/{size.In} in, {st.Amount} out)");
                want(c.PowerUse >= ConstructRefining.PowerOf(c, si), $"the {what} draws {c.PowerUse} W, want {ConstructRefining.PowerOf(c, si)}");
                want(st.Material == output || st.Amount == 0, $"the {what} made {names.NameOf(st.Material)}");
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var s = 0; s < 60; s++)
                    ConstructRefining.Step(w);
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                want(bytes == 0, $"the {what}'s step allocates ({bytes} B)");
                report += $"{perSecond:0.#}/s ";
                if (square == 2)
                {
                    // A wrecked block keeps its square (the split doesn't change) and adds nothing until it is mended.
                    var blockName = BlockOf(line);
                    var block = PartNamed(c, blockName, 3);
                    c.Parts[block].Broken = true;
                    c.Rebuild();
                    var hurt = ConstructRefining.RefineOf(c, si);
                    var hurtOk = MachineBlocks.TryOf(c, si, out var asm) && asm.SquareCount == 1 && asm.Broken == 1;
                    want(hurtOk && hurt.R4 == size.R4 - (4 + square) && hurt.Shares == size.Shares - 1, $"a wrecked {blockName}: x{hurt.Rate} on {hurt.Shares} shares, {asm.SquareCount} squares, {asm.Broken} wrecked");
                    want(ConstructRefining.SizeText(c, si).Contains("wrecked"), $"the {what}'s size text: \"{ConstructRefining.SizeText(c, si)}\"");
                    c.Parts[block].Broken = false;
                    c.Rebuild();
                    want(ConstructRefining.RefineOf(c, si).R4 == size.R4, $"a mended {blockName}: x{ConstructRefining.RefineOf(c, si).Rate}");
                }
                w.Remove(c);
            }
        Line($"machine tiers: refining at {report}");

        // ---- No gate: a bare Core takes every ore.
        var low = TierStation(w, "Smelter", spot, want);
        if (low == null)
            return;
        var ls = PartNamed(low, "Smelter");
        var lowIn = PartNamed(low, "Materials Bin");
        CStore ss = w.StoreOf(low, ls)!, src = w.StoreOf(low, lowIn)!;
        var inv = new SandboxInventory();
        string Look() => ConstructRefining.Look(low, ls, ss, false, inv);
        want(Look().Contains("copper ore") && Look().Contains("gold ore") && !Look().Contains("needs tier") && Look().Contains("x1: weld its blocks"), $"an empty bare Smelter says \"{Look()}\"");
        w.Deposit(low, lowIn, 20, copper);
        Run(1.5f);
        want(src.Amount < 20 && ss.Refused != copper, $"copper ore into a bare Smelter (input {ss.InAmount}, bin {src.Amount}, refused {ss.Refused})");
        Run(4);
        var made = w.StoreOf(low, PartNamed(low, "Materials Bin", 1))!;
        want((ss.Material == names.IdOf("copper") || made.Material == names.IdOf("copper")) && ss.Amount + made.Amount > 0, $"a bare Smelter didn't make copper ({ss.Amount} {names.NameOf(ss.Material)}, bin {made.Amount})");
        w.Remove(low);
        low = TierStation(w, "Smelter", spot, want);
        if (low == null)
            return;
        ls = PartNamed(low, "Smelter");
        ss = w.StoreOf(low, ls)!;
        inv.AddMaterial(goldOre, 8);
        want(ConstructRefining.TipMaterial(inv, low, ls, ss) == goldOre, "F wouldn't tip gold ore into a bare Smelter");
        want(w.Feed(low, ls, 20, goldOre) > 0, "gold ore wasn't fed into a bare Smelter");
        Run(4);
        made = w.StoreOf(low, PartNamed(low, "Materials Bin", 1))!;
        want((ss.Material == gold || made.Material == gold) && ss.Amount + made.Amount > 0 && ConstructRefining.StateOf(table, low, ls, ss, out _) != RefineState.TierLow, $"a bare Smelter didn't make gold ({ss.Amount} {names.NameOf(ss.Material)}, bin {made.Amount})");
        w.Remove(low);
    }

    /// <summary>"Gathering network": the gate needs nothing new on the wire: a client works out the drill's refusal from the same table, and hears a higher tier work.</summary>
    private static void GatherTierNet(Game server, Game a, ResourceField f, ref double now, System.Diagnostics.Stopwatch clock)
    {
        var w = server.Constructs;
        Vector3 On(float x, float z) => new(x, f.Ground(x, z) - 0.3f, z);
        var refused = GatherBody(w, "Drill Module", On(TierDepositX, 0));
        var works = GatherBody(w, "Workshop Drill Module", On(TierDepositX + 1, 0));
        Pump(server, [a], 1.0, ref now, clock);
        var hs = w.StoreOf(refused, 0)!;
        CStore? Client(Construct c) => a.Constructs.Get(c.Id) is { } cc ? a.Constructs.StoreOf(cc, 0) : null;
        var look = Client(refused) is { } cs && a.Constructs.Get(refused.Id) is { } copy ? Program.GathererLook(copy.DefOf(0), cs, new ConstructHit { Body = copy, Part = 0 }) : "(no copy)";
        if (hs.Amount != 0 || hs.Busy || Client(refused) is not { Amount: 0, Busy: false } || !look.Contains("copper vein needs a tier 2 drill"))
            Fail($"gathering network: a tier 1 drill on copper: host {hs.Amount}, client {Client(refused)?.Amount}, \"{look}\"");
        var names = RecyclingTable.Current;
        if (Client(works) is not { Busy: true, Amount: > 0 } ws || ws.Material != names.IdOf("copper ore"))
            Fail($"gathering network: the client didn't hear the tier 2 drill on copper ({Client(works)?.Amount}, busy {Client(works)?.Busy})");
        w.Remove(refused);
        w.Remove(works);
        Pump(server, [a], 0.2, ref now, clock);
    }

    private const float TierDepositX = 34;

    /// <summary>
    /// Bigger means bigger everywhere (the merged receivers' Lesson): at every tier the collider, a ray, the outline, a
    /// player and a ghost all meet the grown shape, out where tier 1's would not reach. Then the real attaching path for
    /// parts too heavy to carry, the welder's socket weld: every tier, on a loose body, its bottom socket onto a Foundation,
    /// and a Frame Block welded onto its side socket, landing on the 0.25 m grid.
    /// </summary>
    private static void TierShapes(Map yard, Action<bool, string> want)
    {
        yard.RestoreProps();
        World.SetMap(yard);
        var w = new ConstructWorld();
        foreach (var line in (string[])["Drill Module", "Saw Module"])
            for (var tier = 2; tier <= ConstructParts.MaxTier; tier++)
            {
                var name = TierName(line, tier);
                var d = ConstructParts.Need(name);
                var t1 = ConstructParts.Need(line);
                // A pinned body at the origin of a frame of its own, high enough to keep clear of the ground.
                if (SwBody(w, name, new Vector3(0, 12, 0), Quaternion.Identity, pinned: true) is not { } c)
                    continue;
                var solids = c.SolidCount(0);
                c.ShapeBounds(0, out var omn, out var omx);
                want(solids == d.SolidBoxes && Vector3.DistanceSquared(omn, d.BoundsMin) < 1e-6f && Vector3.DistanceSquared(omx, d.BoundsMax) < 1e-6f, $"{name}: the outline {omn} to {omx}, bounds {d.BoundsMin} to {d.BoundsMax}, {solids} solid boxes");
                // The side wall, between tier 1's side and this one's, seen along x: it's solid out there.
                var wall = d.Boxes[..d.SolidBoxes].Where(b => b.Half.Y > 0.05f && b.Center.X + b.Half.X > t1.BoundsMax.X + 0.05f).MaxBy(b => b.Center.X + b.Half.X);
                var hitAt = new Vector3(0, wall.Center.Y, wall.Center.Z);
                var from = c.ToWorld(hitAt with { X = wall.Center.X + wall.Half.X + 0.6f });
                var hit = w.Raycast(from, -Vector3.UnitX, 2f, out var h, null) && h.Body == c;
                want(hit && MathF.Abs(h.Distance - 0.6f) < 0.02f, $"{name}: a ray at its wall hit {(hit ? h.Distance.ToString("0.000") : "nothing")}, want 0.6 m");
                var ms = new MoveState { Position = c.ToWorld(new Vector3(wall.Center.X + wall.Half.X - 0.04f, wall.Center.Y - wall.Half.Y + 0.02f, wall.Center.Z)), Grounded = false };
                w.BlockPlayer(ref ms, World.PlayerHeight, server: true);
                var rest = ms.Position - c.Pos;
                want(rest.X > wall.Center.X + wall.Half.X + World.PlayerRadius - 0.05f || rest.Y >= wall.Center.Y + wall.Half.Y - 0.02f, $"{name}: a player in its wall stayed at {rest}");
                want(ConstructBuild.Blocked(c, ConstructParts.Need("Frame Block"), new Vector3(wall.Center.X, wall.Center.Y, wall.Center.Z), 0), $"{name}: a ghost inside its wall isn't blocked");
                w.Remove(c);
            }

        var hands = FwHands();
        foreach (var line in (string[])["Drill Module", "Saw Module", "Sawmill", "Smelter"])
            for (var tier = 1; tier <= (line is "Smelter" or "Sawmill" ? 1 : ConstructParts.MaxTier); tier++) // (a block machine's Core: one size, its blocks make it bigger)
            {
                var name = TierName(line, tier);
                if (SwBody(w, "Foundation", new Vector3(0, 12, 0), Quaternion.Identity, pinned: true) is not { } baseC
                    || SwBody(w, name, new Vector3(6, 14, 0), Quaternion.Identity, pinned: false) is not { } loose)
                    continue;
                var d = loose.DefOf(0);
                var flow = new SocketWeldFlow();
                var target = new WeldTarget { Body = baseC.Id, Part = 0, Socket = (byte)SwSocket(baseC.DefOf(0), d.IsGatherer ? "top13" : "top11") }; // (a bit hangs over the edge)
                flow.PickSource(loose.Id, 0, SwSocket(d, "bottom"));
                flow.PickTarget(baseC, target, loose, null);
                for (var turn = 0; turn < 3 && SocketWeld.Check(w, null, loose, 0, SwSocket(d, "bottom"), baseC, target, flow.Angle, ReadOnlySpan<Vector3>.Empty) != null; turn++)
                    flow.NextVariant(loose, baseC);
                var why = hands.BeginSocketWeld(w, 0, new Vector3(3.5f, 13.5f, 1), loose.Id, 0, SwSocket(d, "bottom"), target, flow.Angle, 0);
                if (baseC.Dirty)
                    baseC.Rebuild();
                var ok = why == null && w.Get(loose.Id) == null && baseC.PartCount == 2 && baseC.FreeformCount == 0;
                want(ok, $"a socket weld of the {name} onto a Foundation: {why ?? "not one body on the grid"} ({baseC.PartCount} parts, {baseC.FreeformCount} freeform)");
                if (ok)
                {
                    want(w.StoreOf(baseC, 1) != null, $"the welded {name} has no store");
                    var at = Array.FindIndex(d.Sockets, s => s.Name == "+x");
                    var sp = ConstructBuild.Place(baseC, 1, at, ConstructParts.Need("Frame Block"), SwSocket(ConstructParts.Need("Frame Block"), "-x"), 0, out var g);
                    want(sp == null, $"a Frame Block on the {name}'s +x socket: {sp}");
                    if (sp == null)
                    {
                        var rel = g.Pos - baseC.Parts[1].Pos;
                        want(MathF.Abs(rel.X * 4 - MathF.Round(rel.X * 4)) < 0.01f && MathF.Abs(rel.Y * 4 - MathF.Round(rel.Y * 4)) < 0.01f && MathF.Abs(rel.Z * 4 - MathF.Round(rel.Z * 4)) < 0.01f || tier == 1, $"the Frame Block on the {name} lands off the grid ({rel})");
                    }
                }
                w.Remove(baseC);
                if (w.Get(loose.Id) is { } left)
                    w.Remove(left);
            }
    }

    /// <summary>
    /// Tier 5 modules on a vehicle, driven: a Plasma Drill Module and a Plasma Saw Module on a 4x4 Truck, fitted through the
    /// building rules where a bit reaches the ground. It still rolls and steers its load away, and parked over a vein the bit
    /// is at the ground and the drill works on the truck's own battery, in survival; brought to a forest, the saw cuts.
    /// </summary>
    private static void TierOnVehicle(Action<bool, string> want)
    {
        if (ConstructBuild.FindBlueprint("4x4 Truck") is not { } truck || Maps.Find(GatherMap) is not { } yard || yard.Sandbox == null)
        {
            want(false, "no 4x4 Truck blueprint, or no map to drive it on");
            return;
        }
        var keep = yard.Sandbox.Resources;
        yard.RestoreProps();
        World.SetMap(yard);
        if (FlatLane(yard) is not { } lane)
        {
            want(false, $"no flat lane on {yard.Name}");
            return;
        }
        var rules = new SandboxResources { Generate = false, Deposits = [new SandboxDeposit("iron vein", lane.X, lane.Z, 45, 1, 0)] };
        yard.Sandbox.Resources = rules;
        yard.DropResources();
        yard.RestoreProps();
        World.SetMap(yard);
        try
        {
            var f = yard.Resources!;
            var w = new ConstructWorld { Resources = f, CreativeRecycling = false };
            var q = World.Query;
            if (ConstructBuild.BuildOnGround(w, truck, ConstructWorld.Ground(q, lane.X, lane.Z), 0, out var why) is not { } car)
            {
                want(false, $"no room for the truck: {why}");
                return;
            }
            DriveSteps(w, q, 90);
            // Fits a module where its lowest point comes nearest the wheels' (a drill), or anywhere (a saw); upright.
            int Mount(ConstructPartDef def, bool low)
            {
                var bottom = Array.FindIndex(def.Sockets, s => s.Name == "bottom");
                var (part, socket, turn, best) = (-1, -1, 0, float.MaxValue);
                for (var i = 0; i < car.PartCount; i++)
                    for (var s = 0; s < car.DefOf(i).Sockets.Length; s++)
                        for (var spin = 0; spin < 4; spin++)
                        {
                            if (ConstructBuild.Place(car, i, s, def, bottom, spin, out var g) != null || Rot24.Apply(g.Rot, Vector3.UnitY).Y < 0.9f || car.Parts[i].Seg != 0)
                                continue;
                            var tip = g.Pos.Y + def.BoundsMin.Y - car.LocalMin.Y;
                            var score = low ? MathF.Abs(tip - 0.1f) : -tip;
                            if (tip > 0.04f && score < best)
                                (part, socket, turn, best) = (i, s, spin, score);
                        }
                if (part < 0)
                    return -1;
                ConstructBuild.Place(car, part, socket, def, bottom, turn, out var ghost);
                var at = ConstructBuild.Attach(w, car, def, ghost);
                car.Rebuild();
                return at;
            }
            var drillDef = ConstructParts.Need("Plasma Drill Module");
            var sawDef = ConstructParts.Need("Plasma Saw Module");
            int drill = Mount(drillDef, true), saw = Mount(sawDef, false);
            if (drill < 0 || saw < 0)
            {
                want(false, $"tier 5 modules don't fit a truck (drill {drill}, saw {saw})");
                return;
            }
            CStore ds = w.StoreOf(car, drill)!, ss = w.StoreOf(car, saw)!;
            want(car.Parts[drill].Powered && car.Parts[saw].Powered, $"the truck's battery doesn't reach them ({car.Parts[drill].Powered}, {car.Parts[saw].Powered})");
            var start = car.WorldCom;
            Seat(car);
            for (var t = 0; t < 4 * World.TickRate; t++)
            {
                DriveKeys(car, Buttons.Forward);
                w.Step(q, World.TickDt);
            }
            var moved = Vector3.Distance(start with { Y = 0 }, car.WorldCom with { Y = 0 });
            car.Driver = 255;
            for (var t = 0; t < 6 * World.TickRate && car.Vel.Length() > StopSpeed; t++)
            {
                DriveKeys(car, Buttons.Back);
                w.Step(q, World.TickDt);
            }
            for (var t = 0; t < World.TickRate && car.Vel.Length() > StopSpeed; t++)
                w.Step(q, World.TickDt);
            ConstructGatherer.WorkBox(car, drill, out var bit, out var tipY, out _);
            var gap = tipY - f.Ground(bit.X, bit.Z);
            ds.Amount = 0; // (its buffer filled on the way, wherever the bit touched)
            var before = ds.Amount;
            var charge = car.Charge;
            for (var t = 0; t < 2 * World.TickRate; t++)
                w.Step(q, World.TickDt);
            ConstructGatherer.WorkBox(car, drill, out bit, out tipY, out _);
            var worked = ds.Amount - before;
            Line($"machine tiers: tier 5 modules on a {car.Mass:0} kg truck: {moved:0.0} m in 4 s, bit {gap:0.00} m over the ground, {worked} ore in 2 s, {charge - car.Charge:0} J");
            want(moved > 8, $"the truck with tier 5 modules only went {moved:0.0} m");
            want(gap <= ConstructGatherer.GroundSlack && worked >= 2 * drillDef.GatherRate * 0.9f && ds.Material == RecyclingTable.Current.IdOf("iron ore"), $"the mounted drill: bit {gap:0.00} m over the ground, {worked} in 2 s (busy {ds.Busy}, charge {car.Charge})");

            // Brought to a forest (made where it stands: the yard has no room to drive to one).
            ConstructGatherer.WorkBox(car, saw, out var blade, out _, out var reach);
            rules.Deposits = [new SandboxDeposit("forest", blade.X, blade.Z, 18, 1, 0)];
            var forest = new ResourceField(yard, ResourceTable.Current, rules);
            uint tree = 0;
            for (var seed = 1; seed < 64 && !forest.NearestTree(blade, reach, out tree); seed++) // (where the module fits decides where the blade stands: find a layout with a tree there)
            {
                rules.Seed = seed;
                forest = new ResourceField(yard, ResourceTable.Current, rules);
            }
            want(forest.NearestTree(blade, reach, out tree), $"no tree in the saw's reach ({reach:0.0} m)");
            w.Resources = forest;
            for (var t = 0; t < 0.6f * World.TickRate; t++)
                ConstructGatherer.Step(w);
            want(ss.Amount > 0 || forest.IsFelled(tree), $"the mounted saw cut nothing (reach {reach:0.0} m, busy {ss.Busy})");
        }
        finally
        {
            yard.Sandbox.Resources = keep;
            yard.DropResources();
            yard.RestoreProps();
        }
    }

    private const float StopSpeed = 0.05f;

    /// <summary>A stretch of flat, open ground to drive on, 60 m long and 10 wide, or null.</summary>
    private static Vector3? FlatLane(Map map)
    {
        var q = World.Query;
        for (var z = -120f; z <= 120f; z += 16)
            for (var x = -120f; x <= 120f; x += 16)
            {
                var y = ConstructWorld.Ground(q, x, z).Y;
                var flat = true;
                for (var dz = -30f; dz <= 30f && flat; dz += 3)
                    for (var dx = -5f; dx <= 5f && flat; dx += 2.5f)
                        flat = MathF.Abs(ConstructWorld.Ground(q, x + dx, z + dz).Y - y) < 0.15f;
                if (flat)
                    return new Vector3(x, y, z);
            }
        return null;
    }
}
