using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop;

/// <summary>
/// <c>--engine-socket-check [MODULE,...] [--style proud|flush|well|opening]</c> (Sean, 2026-12-03: "the sockets on the ship still aren't
/// functional sockets"): an engine module (a blueprint with a "module" block, default Module Engine XS and a longer welded train like
/// Sean's) fitted onto a Round Module Socket of its size on a deck, kind Engine, in each style asked (default every one): the room, the
/// fit as Survival has it (<see cref="ModuleSockets.FitRefusal"/>), the fit itself, and whether the works find the bell's train through the
/// plug and plate (<see cref="CWorksHead"/>: its mount, its share of push, what holds it back). Headless, on the Proving Ground.
/// </summary>
public static class EngineSocketCheck
{
    public static int Cli(string[] args)
    {
        string Arg(string name, string def) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? def;
        var names = Arg("--engine-socket-check", "");
        var list = names.Length > 0 && !names.StartsWith("--") ? names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList() : ["Module Engine XS", Long];
        var styleArg = Arg("--style", "");
        WriteStand = Arg("--write-stand", "");
        ModStyle[] styles = styleArg.Length == 0 ? [ModStyle.Through, ModStyle.Opening, ModStyle.Flush, ModStyle.Proud]
            : [styleArg.ToLowerInvariant() switch { "proud" => ModStyle.Proud, "flush" => ModStyle.Flush, "well" => ModStyle.Opening, _ => ModStyle.Through }];
        if (Maps.Find("Proving Ground") is not { } yard)
        {
            Console.WriteLine("engine-socket-check: no Proving Ground map");
            return 1;
        }
        yard.RestoreProps();
        World.SetMap(yard);
        var fails = 0;
        foreach (var name in list)
            foreach (var style in styles)
                fails += One(name, style);
        Console.WriteLine($"engine-socket-check: {fails} failure(s)");
        return fails;
    }

    /// <summary>A welded engine like Sean's (2026-12-03): the Drive Nozzle XS on a 1 m round plug, and a long train behind it through the plug's hole.</summary>
    public const string Long = "long train";

    private static string WriteStand = ""; // (--write-stand DIR: each stand's blueprint written there, for a window shot)

    private static ConstructBuild.Blueprint? Blueprint(string name)
    {
        if (name != Long)
            return ConstructBuild.FindBlueprint(name);
        var s = new BlueprintScript("Engine Socket Check Long");
        var plug = s.Root("Round Module Plug 1 m", Vector3.Zero);
        var bell = s.Onto(plug, "s0.0", "Drive Nozzle XS", "mount");
        var at = s.Onto(bell, "train", "Reaction Chamber XS", "front");
        foreach (var piece in (string[])["Fuel Injector XS", "Igniter XS", "Fuel Buffer XS", "Fuel Buffer XS", "Sensor Ring XS"])
            at = s.Onto(at, "back", piece, "front");
        var bp = ConstructBuild.ParseBlueprint(s.Text(), "engine-socket-check-long.json");
        return bp;
    }

    private static int One(string name, ModStyle style)
    {
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"[engine-socket] {(ok ? "OK  " : "FAIL")} {name}, {style}: {what}");
            if (!ok)
                fails++;
        }
        if (Blueprint(name) is not { } bp)
        {
            Say(false, "no such blueprint");
            return fails;
        }
        var world = new ConstructWorld { CreativeRecycling = true };
        var loose = ConstructBuild.BuildOnGround(world, bp, ConstructWorld.Ground(World.Query, 12, 0), 0, out var whyLoose);
        if (loose == null)
        {
            Say(false, $"it doesn't build: {whyLoose}");
            return fails;
        }
        loose.Dirty = true;
        loose.Rebuild();
        var plug = ConstructEdits.RootPlug(loose);
        if (plug < 0)
        {
            Say(false, "no plug at its root");
            return fails;
        }
        var mi = ModuleSockets.ModuleOfPart(loose, plug);
        var m = loose.Modules[mi];
        var d = loose.DefOf(plug);
        var depth = MathF.Ceiling((-m.Min.Y + 0.1f) / ModuleSocketTable.Current.DepthStep) * ModuleSocketTable.Current.DepthStep;
        Console.WriteLine($"[engine-socket]      loose: {loose.PartCount} parts, {ModuleSocketTable.TagNames[(int)m.Primary]} module, {m.Mass:0} kg, {m.Thrust / 1000:0} kN, from {m.Min.Y:0.00} to {m.Max.Y:0.00} m over its plug's face");

        var s = new BlueprintScript("Engine Socket Stand");
        var deck = s.Root("Plate Steel 2 m", new Vector3(0, 4, 0), Orient.Upright);
        var plate = s.Socket(deck, "front00", d.ModW, d.ModL, ModKind.Engine, style, style == ModStyle.Proud ? 0 : Math.Min(depth, ModuleSocketTable.Current.MostDepth(ConstructParts.Need(d.ModRound ? $"Round Module Socket {d.ModW} m" : $"Module Socket {d.ModW}x{d.ModL}"), style)), by: "bc", round: d.ModRound);
        if (WriteStand.Length > 0)
            File.WriteAllText(Path.Combine(WriteStand, $"EngineSocketStand{style}.json"), s.Text().Replace("Engine Socket Stand", $"Engine Socket Stand {style}"));
        var stand = ConstructBuild.Build(world, ConstructBuild.ParseBlueprint(s.Text(), "engine-socket-stand.json"), ConstructWorld.Ground(World.Query, 0, 0) + new Vector3(0, 4, 0), Quaternion.Identity, out var whyStand);
        if (stand == null)
        {
            Say(false, $"the stand doesn't build: {whyStand}");
            return fails;
        }
        stand.Pinned = true;
        stand.Dirty = true;
        stand.Rebuild();
        for (var t = 0; t < 2 * World.TickRate && stand.ModSockets.Length > 0 && ModuleCut.Wants(stand.ModSockets[0]); t++)
            world.Step(World.Query, World.TickDt);
        var si = 0;
        var sock = stand.ModSockets[si];
        Say(sock.InTheWay < 0, $"the stand: {ModuleSocketTable.SizeText(sock)} socket, {sock.Style}, depth {sock.Depth:0.00} (wanted {depth:0.00}), seat {sock.Seat:0.00}, behind {sock.Behind:0.00}, room {sock.RoomMin} to {sock.RoomMax}, in the way {(sock.InTheWay < 0 ? "-" : stand.DefOf(sock.InTheWay).Name)}");
        var strict = ConstructEdits.SeatPose(stand, sock, loose, plug, out _, out _, out var seatRot, out var seatPos)
            ?? ModuleSockets.FitRefusal(stand, si, loose, mi, seatRot, seatPos, byHand: true, creative: false);
        Say(strict == null, $"fits by hand as Survival fits it: {strict ?? "yes"}");
        var edits = new ConstructEdits();
        if (edits.FitBody(world, 255, stand, si, loose, plug) is { } why)
        {
            Say(false, $"won't fit: {why}");
            return fails;
        }
        stand.Rebuild();
        Say(stand.ModSockets[si].Module >= 0, $"fitted: module {stand.ModSockets[si].Module}");
        // The works: the bell's head, its mount, its share.
        var heads = 0;
        for (var i = 0; i < stand.PartCount; i++)
        {
            if (stand.DefOf(i).Role != PartRole.Thruster || stand.WorksHeadOf(i) is not (var h and >= 0))
                continue;
            heads++;
            var wh = stand.WorksHeads[h];
            var mount = wh.Mount >= 0 ? stand.DefOf(wh.Mount).Name : "none";
            Say(wh.Asm >= 0 && wh.Cap > ShipWorks.Current.BareShare + 0.01f, $"the {stand.DefOf(i).Name}: mount {mount}, engine {wh.Asm}, share {wh.Cap:0.00}, short of {wh.Short}, stray {(wh.Stray >= 0 ? stand.DefOf(wh.Stray).Name : "-")}");
        }
        Say(heads > 0, $"{heads} drive head(s) in the works");
        return fails;
    }
}
