namespace CallOfSlop;

/// <summary>
/// <c>--weapon-design [FILE.json|all]</c>: weapon designs (the Weapon Designer, WeaponDesign.cs) checked headless. With no file: each
/// shipped turret's design written out and compared with its blueprint in Constructs/Blueprints (the part kit writes them through the
/// same code), saved and read back, then every size, gun and works choice built and read (<see cref="WeaponDesignCheck"/>). With a file:
/// that design's numbers and checks, and its blueprint printed. A dev tool: it allocates freely. The exit code is the failure count.
/// </summary>
public static class WeaponDesignCli
{
    public static int Cli(string[] args)
    {
        var arg = args.SkipWhile(a => !a.Equals("--weapon-design", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"[design] {(ok ? "OK  " : "FAIL")} {what}");
            if (!ok)
                fails++;
        }
        void Show(WeaponDesign d, WeaponDesignCheck.Result r)
        {
            if (r.Refused != null)
            {
                Console.WriteLine($"[design]      {d.Name}: refused, {r.Refused}");
                return;
            }
            Console.WriteLine($"[design]      {d.Name}: {r.Parts} parts, {r.Mass:0} kg, {d.SocketName} {d.Style} {r.Depth:0.00} m deep (most {r.MostDepth:0.##}){(r.Missiles > 0 ? $", {r.Missiles} missiles" : "")}");
            foreach (var g in r.Guns)
                Console.WriteLine($"[design]        {g.Name}: {g.Damage:0} a shot, {g.Rpm:0} rpm, {g.Mag} a load, reload {g.Reload:0.0} s{(g.Ready ? ", ready magazine" : "")}{(g.Problem.Length > 0 ? $" ({g.Problem})" : "")}");
            foreach (var (ok, text) in r.Checks)
                Console.WriteLine($"[design]        {(ok ? "ok" : "!!")} {text}");
            foreach (var w in r.Warnings)
                Console.WriteLine($"[design]        ~~ {w}");
        }
        if (arg != null && !arg.StartsWith("--") && !arg.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var d = WeaponDesign.FromJson(File.ReadAllText(arg), out var why);
            if (d == null)
            {
                Say(false, $"{arg}: {why}");
                return fails;
            }
            var r = WeaponDesignCheck.Run(d);
            Show(d, r);
            Say(r.Ok, $"{d.Name}: {(r.Ok ? "builds and passes its checks" : r.Refused ?? "a check failed")}");
            if (r.Refused == null)
                Console.WriteLine(d.Text(r.Depth));
            return fails;
        }
        foreach (var s in WeaponDesign.Shipped)
        {
            var path = Path.Combine(AppFolders.Data, "Constructs", "Blueprints", s.File);
            var text = s.Design.Text(s.Depth, s.About, "Written by the part kit (turret_module).");
            Say(File.Exists(path) && File.ReadAllText(path).ReplaceLineEndings("\n") == text, $"{s.Design.Name}: its design writes {s.File} as shipped");
            var back = WeaponDesign.FromJson(s.Design.ToJson(), out var why);
            Say(back != null && why == null && back.ToJson() == s.Design.ToJson(), $"{s.Design.Name}: saved and read back the same{(why != null ? $" ({why})" : "")}");
            var r = WeaponDesignCheck.Run(s.Design);
            Show(s.Design, r);
            Say(r.Ok && Math.Abs(r.Depth - s.Depth) < 0.01, $"{s.Design.Name}: builds, passes its checks, wants a {r.Depth:0.00} m socket (shipped text says {s.Depth:0.00})");
        }
        // Every choice (sampled: each gun at each size with the full works, then each works choice with the Autocannon).
        var tried = new List<WeaponDesign>();
        foreach (var size in new[] { 'S', 'M' })
        {
            foreach (var gun in WeaponDesign.Guns)
                tried.Add(new WeaponDesign { Name = $"Try {size} {gun}", Size = size, Gun = gun, Ready = size == 'M' });
            for (var seg = 1; seg <= WeaponDesign.MostSegments(size); seg++)
                foreach (var loader in new[] { true, false })
                    foreach (var house in new[] { true, false })
                        tried.Add(new WeaponDesign { Name = $"Try {size} {seg}{(loader ? " loader" : "")}{(house ? " house" : "")}", Size = size, Segments = seg, Loader = loader, Gunhouse = house });
        }
        // Sized pieces (Sean's answer Q5): a ring between its size's own and the widest its plug takes, and a loader serving a share of guns;
        // each saved and read back (a sized field is written only when set).
        foreach (var size in new[] { 'S', 'M' })
            foreach (var cm in new[] { (WeaponDesign.RingLeastCm(size) + WeaponDesign.RingMostCm(size)) / 2 / WeaponDesign.RingStepCm * WeaponDesign.RingStepCm, WeaponDesign.RingMostCm(size) })
                foreach (var serves in new[] { 0f, size == 'M' ? 3f : 0.5f })
                {
                    var d = new WeaponDesign { Name = $"Try {size} ring {cm} serves {serves:0.#}", Size = size, RingCm = cm, Serves = serves, Ready = size == 'M' };
                    var back = WeaponDesign.FromJson(d.ToJson(), out var why);
                    Say(back != null && why == null && back.ToJson() == d.ToJson() && back.RingPart() == d.RingPart() && back.LoaderPart() == d.LoaderPart(), $"{d.Name}: saved and read back the same, {d.RingPart()}{(why != null ? $" ({why})" : "")}");
                    tried.Add(d);
                }
        foreach (var size in new[] { 'S', 'M' })
            foreach (var gun in WeaponDesign.Guns)
            {
                tried.Add(new WeaponDesign { Name = $"Try hardpoint {size} {gun}", Mount = WeaponMount.Hardpoint, Size = size, Gun = gun, Box = true });
                tried.Add(new WeaponDesign { Name = $"Try casemate {size} {gun}", Mount = WeaponMount.Casemate, Size = size, Gun = gun, Box = size == 'S' });
            }
        tried.Add(new WeaponDesign { Name = "Try hardpoint M bare", Mount = WeaponMount.Hardpoint, Size = 'M', Gun = "Cannon" });
        foreach (var gun in WeaponDesign.Guns)
            tried.Add(new WeaponDesign { Name = $"Try spinal {gun}", Mount = WeaponMount.Spinal, Gun = gun });
        foreach (var l in WeaponDesign.Launchers)
            foreach (var hoist in new[] { true, false })
                tried.Add(new WeaponDesign { Name = $"Try {l}{(hoist ? " hoist" : "")}", Mount = WeaponMount.Launcher, Launcher = l, Hoist = hoist, Magazine = 4, Count = hoist ? WeaponDesign.PylonMost : 1 });
        foreach (var s in WeaponDesign.Starts)
        {
            var back = WeaponDesign.FromJson(s.ToJson(), out var why);
            Say(back != null && why == null && back.ToJson() == s.ToJson(), $"{s.Name}: saved and read back the same{(why != null ? $" ({why})" : "")}");
            var r = WeaponDesignCheck.Run(s);
            Show(s, r);
            Say(r.Ok, $"{s.Name}: builds and passes its checks as a design");
        }
        var built = 0;
        foreach (var d in tried)
        {
            var r = WeaponDesignCheck.Run(d);
            Show(d, r);
            if (r.Ok)
                built++;
            if (r.Ok && d.Mount == WeaponMount.Turret) // (the depth a ship's socket is cut to, worked out unbuilt: never shallower than the built one)
                Say(d.TurretDepth() >= r.Depth - 1e-3, $"{d.Name}: a ship's socket for it is cut {d.TurretDepth():0.00} m deep unbuilt (built, it needs {r.Depth:0.00})");
        }
        Console.WriteLine($"[design] {built} of {tried.Count} choices build and pass their checks (a refused one says why: the designer shows it)");
        Say(built > 0, "some choices build");
        Console.WriteLine($"weapon-design: {fails} failure(s)");
        return fails;
    }
}
