using System.Diagnostics;
using System.Text;

namespace CallOfSlop;

/// <summary>
/// <c>--economy-sim [--hours H] [--map NAME] [--start ID] [--warp W] [--lay POWER:PLANET:KIND]</c>: a headless host plays a Survival world with nobody at the keys for H hours of
/// game time (default 4) as fast as the machine runs it: the stations' needs, their haulers flying their routes, the powers' controllers, the
/// territory's goods, consignments, camps and hardship, all the real code. Every hour of play it writes each station's stock, line by line,
/// to <c>economy-sim.txt</c> next to the DLL, and at the end the lines that ran dry or filled up. <c>--warp W</c> asks for space time W times
/// faster (as a player at the command view's time speed: legs between planets take months of space time; the rule slows it while ships thrust). A multi-minute run: ask the user first.
/// <c>--fast [--real M] [--every H] [--step S]</c>: after M minutes of play in full (default 5: the stations built, the haulers out), the economy alone
/// S seconds of play a step (default 10) (<see cref="Game.EconomyFastSecond"/>: every hauler a record, no world step), so years of play run in minutes
/// (up to 200 years on the 64-bit economy clock); a look every H hours (default 1, or 30 days past 500 hours). <c>--fluid</c>: the same skip by the
/// fluid pass (<see cref="Game.EconomySkip"/>), up to 1000 years. <c>--person-at STATION[:MINUTES]</c>: a person stands by that station (records
/// there come in as ships). <c>--save-check</c>: the records written and read back.
/// </summary>
public static class EconomySimCheck
{
    public static int Cli(string[] args)
    {
        string? Val(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var fluid = args.Contains("--fluid", StringComparer.OrdinalIgnoreCase); // (after the warm-up, the fluid pass: GameHaulFluid.cs)
        var fast = fluid || args.Contains("--fast", StringComparer.OrdinalIgnoreCase);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var hours = double.TryParse(Val("--hours"), inv, out var h) ? Math.Clamp(h, 0.1, fluid ? 24 * 365 * 1000 : fast ? 24 * 365 * 200 : 48) : 4;
        var real = double.TryParse(Val("--real"), inv, out var rm) ? Math.Max(0, rm) : 5; // (fast: minutes of play stepped in full first, so the stations are built and the haulers out)
        var every = double.TryParse(Val("--every"), inv, out var ev) ? Math.Max(0.1, ev) : hours > 500 ? 24 * 30 : 1; // (hours between looks)
        Space.StarSystems.Reload();
        if (Maps.Find(Val("--map") ?? "Caledon") is not { } map)
        {
            Console.WriteLine("[economy-sim] no such map");
            return 1;
        }
        Game.SeedNextGame = 7;
        using var g = new Game(NetPeer.Offline(), new Audio(), "Keeper", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        g.SetSandboxSurvival(true); // (before the mode: setting it starts the world, and its opening places the start's stations)
        g.SetStoryStart(Val("--start") ?? "Interactions");
        g.Mode = GameMode.Sandbox;
        double now = 0;
        void Step()
        {
            now += World.TickDt;
            g.Update(now, World.TickDt);
        }
        for (var i = 0; i < 3600 && g.Phase != MatchPhase.Playing; i++)
            Step();
        World.Enter(g.Place);
        var warp = int.TryParse(Val("--warp"), out var wv) ? Math.Clamp(wv, 1, Space.SpaceClock.MaxSpeed) : 1;
        if (Val("--person-at") is { } person) // (STATION[:MINUTES]: a person by a station, to see records come in as ships and go back: GameHaulRecords.cs)
            Console.WriteLine($"[economy-sim] {g.EconomySimPerson(person)}");
        if (Val("--lay") is { } lay) // (POWER:PLANET:KIND: a site laid at once, as a power would lay it: GameStationLife.cs)
            Console.WriteLine($"[economy-sim] {g.EconomySimLay(lay)}");
        var outPath = Path.Combine(AppContext.BaseDirectory, "economy-sim.txt");
        var sb = new StringBuilder();
        var all = StationMarkets.All;
        var low = new int[all.Length][];
        var high = new int[all.Length][];
        for (var d = 0; d < all.Length; d++)
            (low[d], high[d]) = (new int[all[d].Goods.Length + all[d].Parts.Length], new int[all[d].Goods.Length + all[d].Parts.Length]);
        var wall = Stopwatch.StartNew();
        var perHour = 3600 * World.TickRate;
        var total = (long)(hours * perHour);
        var look = Math.Max(World.TickRate, (long)(every * perHour));
        var warm = fast ? Math.Min(total, (long)(real * 60 * World.TickRate)) : total;
        var stepS = int.TryParse(Val("--step"), out var sv) ? Math.Clamp(sv, 1, 60) : 10; // (fast: seconds of play a step)
        var nextLook = look;
        for (long t = 0; t < total;)
        {
            if (t < warm)
            {
                if (warp > 1 && t % World.TickRate == 0)
                    g.RequestTimeSpeed(warp);
                Step();
                t++;
            }
            else if (fluid)
            {
                var chunk = Math.Min(nextLook - t, total - t);
                if (!g.EconomySkip(chunk / (double)perHour, out var why))
                {
                    Console.WriteLine($"[economy-sim] the fluid pass refused: {why}");
                    return 1;
                }
                t += chunk;
            }
            else
            {
                g.EconomyFastSecond(stepS); // (the economy alone, a step at a time: GameHaulRecords.cs)
                t += stepS * World.TickRate;
            }
            if (t < nextLook && t < total)
                continue;
            nextLook += look;
            var hour = t / (double)perHour;
            if (all.Length != StationMarkets.All.Length)
            {
                // (stations made in play: GameStationLife.cs)
                (all, var was) = (StationMarkets.All, low.Length);
                Array.Resize(ref low, all.Length);
                Array.Resize(ref high, all.Length);
                for (var d = was; d < all.Length; d++)
                    (low[d], high[d]) = (new int[all[d].Goods.Length + all[d].Parts.Length], new int[all[d].Goods.Length + all[d].Parts.Length]);
            }
            sb.Append($"== hour {hour:0.0}{(hour >= 48 ? $" (day {hour / 24:0.0})" : "")} ({wall.Elapsed.TotalMinutes:0.0} min wall; space day {g.EconomySimSpaceDays():0.0}; record legs {g.RecordLegs}, fluid legs {g.FluidLegs})\n");
            for (var d = 0; d < all.Length; d++)
            {
                var m = g.EconomySimMarket(d);
                sb.Append($"  {all[d].Name} ({all[d].Power}{(g.EconomySimLife(d) is { } life ? ", " + life : "")}):");
                for (var k = 0; k < all[d].Goods.Length && k < m.Length && k < low[d].Length; k++)
                {
                    var gd = all[d].Goods[k];
                    sb.Append($" {RecyclingTable.Current.NameOf(gd.Material)} {m[k]}");
                    if (m[k] <= 0)
                        low[d][k]++;
                    else if (m[k] >= gd.Most)
                        high[d][k]++;
                }
                int parts = 0, none = 0;
                for (var j = 0; j < all[d].Parts.Length && all[d].Goods.Length + j < m.Length; j++)
                {
                    var k = all[d].Goods.Length + j;
                    parts += Math.Max(0, m[k]);
                    if (m[k] <= 0)
                    {
                        low[d][k]++;
                        none++;
                    }
                }
                if (all[d].Parts.Length > 0)
                    sb.Append($" | {parts} parts in stock, {none} of {all[d].Parts.Length} lines empty");
                sb.Append('\n');
            }
            sb.Append(g.EconomySimPowers()).Append("; ").Append(g.EconomySimShips()).Append('\n');
            sb.Append("  command view: ").Append(g.HaulTrafficText()).Append('\n'); // (the haulers on a leg a peer is told of: GameHaulTraffic.cs)
            File.WriteAllText(outPath, sb.ToString());
            Console.WriteLine($"[economy-sim] hour {hour:0.0} of {hours:0.0} after {wall.Elapsed.TotalMinutes:0.0} min");
        }
        sb.Append("== parts at the end, by station\n");
        for (var d = 0; d < all.Length; d++)
        {
            if (all[d].Parts.Length == 0)
                continue;
            var m = g.EconomySimMarket(d);
            sb.Append($"  {all[d].Name}:");
            for (var j = 0; j < all[d].Parts.Length && all[d].Goods.Length + j < m.Length; j++)
                sb.Append($" {ConstructParts.Def(all[d].Parts[j].Part)?.Name ?? "?"} {m[all[d].Goods.Length + j]};");
            sb.Append('\n');
        }
        sb.Append("== lines empty or full at the hourly looks\n");
        for (var d = 0; d < all.Length; d++)
            for (var k = 0; k < low[d].Length; k++)
            {
                var name = k < all[d].Goods.Length ? RecyclingTable.Current.NameOf(all[d].Goods[k].Material) : ConstructParts.Def(all[d].Parts[k - all[d].Goods.Length].Part)?.Name ?? "?";
                if (low[d][k] > 0)
                    sb.Append($"  EMPTY {all[d].Name}: {name} at {low[d][k]} look(s)\n");
                if (high[d][k] > 0)
                    sb.Append($"  FULL  {all[d].Name}: {name} at {high[d][k]} look(s)\n");
            }
        File.WriteAllText(outPath, sb.ToString());
        if (args.Contains("--save-check", StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"[economy-sim] {g.EconomySimSaveCheck()}");
        Console.WriteLine($"[economy-sim] done: {hours:0.0} h of play in {wall.Elapsed.TotalMinutes:0.0} min; {outPath}");
        return 0;
    }
}

public sealed partial class Game
{
    /// <summary>The economy sim: station <paramref name="def"/>'s life line (building, for sale, closed, its ledger), or null.</summary>
    internal string? EconomySimLife(int def) => StationLifeLine(def);

    /// <summary>The economy sim's <c>--lay POWER:PLANET:KIND</c>: a site laid now, its labour paid or not.</summary>
    internal string EconomySimLay(string what)
    {
        var bits = what.Split(':');
        if (bits.Length != 3 || CrewPowers.Find(bits[0]) is not (> 0 and var p) || StationLife.Find(bits[2]) is not (>= 0 and var kind))
            return $"--lay {what}: give POWER:PLANET:KIND (kinds: {string.Join(", ", StationLife.Kinds.Select(k => k.Name))})";
        return SiteLay(p, bits[1], kind, 0) ? $"--lay: {bits[0]} lays a {StationLife.Kinds[kind].Name} over {bits[1]}" : $"--lay {what}: no site laid (see callofslop.log)";
    }

    /// <summary>The economy sim: station <paramref name="def"/>'s stock by line (the host's market).</summary>
    internal int[] EconomySimMarket(int def) => MarketOfDef(def).Stock;

    /// <summary>The economy sim: space time since the epoch, in days (0 with no space here).</summary>
    internal double EconomySimSpaceDays() => Space?.Flight is { } f ? f.Clock.Now.Ns / 1e9 / 86400 : 0;

    /// <summary>The economy sim: each power's books, the camps and the hardship, in a line or two.</summary>
    internal string EconomySimPowers()
    {
        var sb = new StringBuilder("  powers:");
        for (byte p = 1; p <= PowerControllers.N; p++)
            if (Controllers.Powers[p] is { Plan: not null } pw && CrewPowers.Of(p) is { } def)
                sb.Append($" {def.Name} {pw.Stock:0} ({pw.ShipCount()} ships)");
        sb.Append("; hardship:");
        foreach (var (planet, hd) in _hardship)
            sb.Append($" {planet} {hd:0.00}");
        sb.Append($"; bands {_bands}; consignments {_consigns.Count}; haulers {_recs.Count} ({_hauls.Count} as ships)");
        return sb.ToString();
    }
}
