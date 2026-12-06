using System.Numerics;
using CallOfSlop.PartKit.Generators;
using CallOfSlop.VehicleKit;

namespace CallOfSlop;

/// <summary>
/// <c>--depot-check [--seconds S]</c> (survival brief X, 2026-12-06): the Tangle Depot spawned headless as a stocked survival site start
/// builds it (power needed), its loose bodies with it, then run: the genset started from its switch and left to burn (how long its
/// fuel lasts on the depot's load), dirt tipped into the ore bunker (the Smelter's hydrogen sorted into the Gas Compressor, made fuel in
/// the tanks), steel fed to the Foundry (its rounds sorted into the Ammo Container, the roof guns fed from it), and the cache read back:
/// the Piece Rack's blanks, the Kit Crates' kits, the drill rig's weight. Prints a line a thing; the exit code is the failures.
/// </summary>
public static class DepotCheck
{
    public static int Cli(string[] args)
    {
        var seconds = int.TryParse(args.SkipWhile(a => !a.Equals("--seconds", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(), out var s) ? s : 120;
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            fails += ok ? 0 : 1;
        }
        if (ConstructBuild.FindBlueprint(TangleDepot.BlueprintName) is not { } bp)
        {
            Console.WriteLine($"--depot-check: no blueprint \"{TangleDepot.BlueprintName}\"");
            return 1;
        }
        var place = VehicleDriveCheck.Place(1);
        var w = new ConstructWorld { PowerRequired = true, StockAll = true };
        var q = new SelfTest.DriveWorld();
        var job = new ConstructBuild.GroundJob(w, bp, null);
        while (!job.Step(2))
        {
        }
        Construct c;
        List<Construct> loose;
        using (place.In())
        {
            c = job.Join(Vector3.Zero, 0, out var why) ?? throw new VehicleKitException($"{bp.Name} doesn't build: {why}");
            loose = ConstructBuild.SpawnBeside(w, c, bp);
        }
        Console.WriteLine($"{bp.Name}: {c.PartCount} parts, {loose.Count} loose bodies");
        var table = RecyclingTable.Current;
        int[] All(string name) => Enumerable.Range(0, c.PartCount).Where(i => c.DefOf(i).Name == name).ToArray();
        int One(string name) => All(name).FirstOrDefault(-1);
        string Holds(int part) => part >= 0 && w.StoreOf(c, part) is { } st ? $"{st.Amount} {(st.Material > 0 ? table.NameOf(st.Material) : "nothing")}" : "no store";

        // The cache as built.
        foreach (var b in loose)
        {
            var kg = Enumerable.Range(0, b.PartCount).Sum(i => b.DefOf(i).Mass);
            var kit = Enumerable.Range(0, b.PartCount).Where(i => b.DefOf(i).IsKitCrate && w.StoreOf(b, i) is { KindN: > 0 }).Select(i => w.StoreOf(b, i)!.KindN).FirstOrDefault();
            Console.WriteLine($"  loose: {b.DefOf(0).Name} body, {b.PartCount} parts, {kg:0} kg{(kit > 0 ? $", packed with {kit} kinds" : "")}, charge {b.Charge:0} kJ");
        }
        var rig = loose.FirstOrDefault(b => Enumerable.Range(0, b.PartCount).Any(i => b.DefOf(i).Name == "Drill Mast"));
        Say(rig != null && Enumerable.Range(0, rig.PartCount).Sum(i => rig.DefOf(i).Mass) <= TangleDepot.RigMostKg, $"a drill rig stands loose in the depot, under {TangleDepot.RigMostKg:0} kg");
        var lamp = loose.FirstOrDefault(b => b.PartCount == 2 && b.DefOf(0).Name == "Battery");
        Say(lamp is { Charge: > 0 }, $"the genset's battery lamp is its own body with charge ({lamp?.Charge ?? 0:0} kJ)");
        Say(loose.Count(b => b.PartCount == 1 && b.DefOf(0).IsKitCrate && w.StoreOf(b, 0) is { KindN: > 0 }) == 3, "three sealed crates of depot stock, packed");
        var rack = One("Piece Rack");
        var blanks = rack >= 0 && w.StoreOf(c, rack) is { } rs ? rs.KindN : 0;
        Say(blanks == TangleDepot.BlankKinds, $"the Piece Rack by the press holds {blanks} kinds of blank ({TangleDepot.BlankKinds} stocked)");
        var crates = All("Kit Crate 2 m").Concat(All("Kit Crate 1 m")).ToArray();
        var packed = crates.Count(i => w.StoreOf(c, i) is { KindN: > 0 });
        Say(packed == crates.Length && crates.Length == TangleDepot.BayCount + 1, $"{packed} of {crates.Length} Kit Crates on the depot packed (a bay each and the Life Support spares)");
        Say(One("Planner Console") >= 0, "a Planner Console in the hall");
        Say(One("Power Lead Reel") >= 0, "a Power Lead Reel for the flatbed");
        Say(All("Fluid Hose Reel").Length == TangleDepot.FuelReels, $"{All("Fluid Hose Reel").Length} Fluid Hose Reels on the shuttle pad");
        var boxes = All("Ammo Container").OrderBy(i => c.Parts[i].Pos.X).ToArray(); // (the refinery's in the west bay, the locker by the east door)
        var locker = boxes.Length > 1 ? boxes[^1] : -1;
        Say(locker >= 0 && w.StoreOf(c, locker) is { } ls && ls.Material == table.IdOf("ammo") && ls.Amount == TangleDepot.LockerAmmo,
            $"the ammunition locker by the door holds {Holds(locker)} ({TangleDepot.LockerAmmo} wanted: {TangleDepot.LockerAmmo * Game.RoundsPerAmmoUnit} sidearm rounds)");

        // Dark until the genset's switch: its mains lamps and its sentries' gates (played proof P1).
        int Lit() => All("Hall Floodlight").Concat(All("Bulkhead Light")).Count(i => c.Parts[i].Out >= 0.5f);
        using (place.In())
            for (var t = 0; t < World.TickRate; t++)
                w.Step(q, World.TickDt);
        var litBefore = Lit();

        // Run: the genset started from its switch.
        var sw = One("Bakelite Switch");
        if (sw >= 0)
            c.Parts[sw].State |= 1;
        var cap = c.FuelCapacity();
        Console.WriteLine($"  fuel: {c.Fuel:0} of {cap:0} l at the start");
        float Run(int secs)
        {
            using (place.In())
                for (var t = 0; t < secs * World.TickRate; t++)
                    w.Step(q, World.TickDt);
            return c.Fuel;
        }
        var f0 = c.Fuel;
        var f1 = Run(60);
        var burn = (f0 - f1) * 60; // l an hour
        Say(c.PlantOut > 0, $"the genset runs from its switch: {c.PlantOut:0.0} kW out, {burn:0.0} l an hour");
        var lamps = All("Hall Floodlight").Length + All("Bulkhead Light").Length;
        Say(litBefore == 0 && Lit() > 0, $"the hall's lamps wait for the genset's switch: {litBefore} lit before, {Lit()} of {lamps} after");
        Say(All("AND Gate").Length == 3, $"{All("AND Gate").Length} sentry gates on the genset's switch");
        if (burn > 0)
            Console.WriteLine($"  the depot's fuel lasts {f1 / burn:0.0} h at this load with nothing tipped");

        // Dirt into the ore bunker with the tanks full: the hydrogen goes on into the hydrogen bunker, so the Smelter's metal behind it
        // still reaches the metal bunker (a sorter holds one material at a time).
        var ore = One("Ore Bunker 4 m");
        var gas = One("Gas Compressor");
        var smelter = One("Smelter");
        var foundry = One("Foundry");
        var dirt = table.IdOf("dirt");
        var steel = table.IdOf("steel");
        var hydrogen = table.IdOf("hydrogen");
        var hStore = Enumerable.Range(0, c.PartCount).Where(i => c.DefOf(i).Name == "Ore Bunker 3 m").OrderBy(i => c.Parts[i].Pos.Z).FirstOrDefault(-1); // (the front one)
        var put = ore >= 0 ? w.Deposit(c, ore, 1600, dirt) : 0;
        var fed = foundry >= 0 ? w.Feed(c, foundry, 60, steel) : 0;
        Console.WriteLine($"  tipped {put} dirt into the ore bunker with the tanks full, fed {fed} steel to the Foundry");
        for (var k = 0; k < seconds / 10; k++)
        {
            Run(10);
            if (k % 3 == 2)
                Console.WriteLine($"  {10 * (k + 1)} s: ore bunker {Holds(ore)}, Smelter {Holds(smelter)}, compressor {Holds(gas)}, hydrogen bunker {Holds(hStore)}, fuel {c.Fuel:0.0} l, Ammo Container {Holds(One("Ammo Container"))}");
        }
        var iron = table.IdOf("iron ore");
        var metal = table.IdOf("metal");
        var metalBunkers = Enumerable.Range(0, c.PartCount).Where(i => c.DefOf(i).Name == "Ore Bunker 3 m").ToArray();
        int MetalIn() => metalBunkers.Sum(i => w.StoreOf(c, i) is { } st && st.Material == metal ? st.Amount : 0) + (foundry >= 0 && w.StoreOf(c, foundry) is { } fs ? fs.MixOf(metal) : 0);
        var m0 = MetalIn();
        w.Deposit(c, ore, 200, iron);
        Run(60);
        Say(MetalIn() > m0, $"iron ore tipped after {put} dirt still smelts through to metal ({m0} to {MetalIn()})");
        Say(hStore >= 0 && w.StoreOf(c, hStore) is { } hs && hs.Material == hydrogen && hs.Amount > 0, $"the hydrogen bunker took what the full tanks couldn't: {Holds(hStore)}");
        // Half the fuel burnt: the compressor makes fuel again, from what is stored.
        c.Fuel = cap * 0.5f;
        var before = c.Fuel;
        Run(seconds);
        Say(c.Fuel > before + 1, $"fuel made from the stored hydrogen: {before:0.0} to {c.Fuel:0.0} l over {seconds} s");
        if (c.Fuel > before + 1)
            Console.WriteLine($"  at that rate 300 l for the shuttle takes {300 / ((c.Fuel - before) / seconds) / 60:0.0} min (while hydrogen lasts)");
        var box = boxes.Length > 0 ? boxes[0] : -1;
        var rounds = box >= 0 ? ConstructAmmo.RoundsIn(w, c, box) : 0;
        Say(rounds > 0, $"the Foundry's rounds reached the Ammo Container: {rounds} rounds");
        var steelBunker = Enumerable.Range(0, c.PartCount).Where(i => c.DefOf(i).Name == "Ore Bunker 3 m" && w.StoreOf(c, i) is { } bs && bs.Material == table.IdOf("ammo")).Count();
        Say(steelBunker == 0, "no rounds in the bunkers (the sorter keeps them to the container)");
        var guns = 0;
        for (var k = 0; k < c.GunCount; k++)
            if (ConstructAmmo.FedFrom(w, c, k, out var from, out var part) && from == c && part == box)
                guns++;
        Say(guns == 3, $"{guns} of {c.GunCount} roof guns fed from the Ammo Container");
        var reserve = All("Ammo Crate").Where(i => c.Parts[i].Pos.Y > 8).Sum(i => (int)c.Parts[i].Rounds);
        Say(reserve >= 3 * TangleDepot.SentryRoundsEach * 9 / 10, $"the roof guns' reserve: {reserve} rounds in their crates ({TangleDepot.SentryRoundsEach} each started; brief Q2 wants 3,500 to 4,500)");
        Console.WriteLine(fails == 0 ? $"{bp.Name}: the cache checks" : $"{bp.Name}: {fails} failure(s)");
        return fails;
    }
}
