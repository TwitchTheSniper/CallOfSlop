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
                Console.WriteLine($"[design]        {g.Name}: {g.Damage:0.###} a shot, {g.Rpm:0} rpm, {g.Mag} a load, reload {g.Reload:0.0} s, {g.Range:0} m, spread {g.SpreadDeg:0.00} deg{(g.Ready ? ", ready magazine" : "")}{(g.Problem.Length > 0 ? $" ({g.Problem})" : "")}");
            foreach (var (ok, text) in r.Checks)
                Console.WriteLine($"[design]        {(ok ? "ok" : "!!")} {text}");
            foreach (var w in r.Warnings)
                Console.WriteLine($"[design]        ~~ {w}");
        }
        if (arg != null && arg.Equals("bores", StringComparison.OrdinalIgnoreCase))
        {
            // (brief 2: every bore of each pattern on a turret and a hardpoint, as a table: the barrel's bore, the receiver's, a shot, rate, load, reach)
            foreach (var mount in WeaponDesign.KitMounts)
                foreach (var pattern in GunKit.CorePatterns)
                {
                    Console.WriteLine($"[bores] {mount} {pattern}: bore | receiver | dmg | rpm | load | reach m | socket");
                    foreach (var mm in WeaponDesign.KitBoresMm(mount, pattern))
                    {
                        var d = new WeaponDesign { Name = $"{pattern} {mm}", Mount = mount, Size = 'S', Kit = new GunKit { Pattern = pattern, Calibres = 9 } };
                        d.SetKitBore(mm);
                        d.KitClampBarrel();
                        var r = WeaponDesignCheck.Run(d);
                        var bore = WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(pattern, mm));
                        if (r.Refused != null || r.Guns.Count == 0)
                            Console.WriteLine($"[bores]   {bore} | {WeaponDesign.BoreWords(mm)} | refused: {r.Refused}");
                        else
                            Console.WriteLine($"[bores]   {bore} | {WeaponDesign.BoreWords(mm)} | {r.Guns[0].Damage:0.###} | {r.Guns[0].Rpm:0} | {r.Guns[0].Mag} | {r.Guns[0].Range:0} | {d.SocketName}");
                    }
                }
            return fails;
        }
        if (arg != null && arg.Equals("pieces", StringComparison.OrdinalIgnoreCase))
        {
            // (brief 3: the Workbench's pieces on a one-gun turret, one at a time: every receiver at its own bore, then on a heavy
            // receiver every barrel kind, splitter, optic, ammo type and fitting; each built as a module and its gun's numbers read off it)
            var pTried = 0;
            var pBuilt = 0;
            void Try(string what, GunKit k, int mm = 0)
            {
                var d = new WeaponDesign { Name = what.Length > WeaponDesign.MaxName ? what[..WeaponDesign.MaxName].TrimEnd() : what, Mount = WeaponMount.Turret, Size = 'S', Kit = k };
                if (mm > 0)
                    d.SetKitBore(mm);
                d.KitClampBarrel();
                var back = WeaponDesign.FromJson(d.ToJson(), out var bwhy);
                Say(back != null && back.ToJson() == d.ToJson(), $"{what}: saved and read back the same{(bwhy != null ? $" ({bwhy})" : "")}");
                var r = WeaponDesignCheck.Run(d);
                pTried++;
                if (r.Ok && r.Guns.Count > 0 && r.Guns[0].Problem.Length == 0)
                    pBuilt++;
                var g = r.Guns.Count > 0 ? r.Guns[0] : default;
                Console.WriteLine(r.Refused != null ? $"[pieces] {what}: refused, {r.Refused}"
                    : $"[pieces] {what}: {(r.Ok ? "ok" : "CHECK " + string.Join("; ", r.Checks.Where(c => !c.Ok).Select(c => c.Text)))} | {g.Damage:0.###} dmg {g.Rpm:0} rpm {g.Mag} load ({g.OwnMag} own) {g.Range:0} m {g.SpreadDeg:0.00} deg kick {g.Kick:0} | {r.GunMass:0} kg{(g.Problem.Length > 0 ? $" | gun: {g.Problem}" : "")}");
            }
            foreach (var pat in GunKit.Patterns)
                Try($"receiver {pat}", new GunKit { Pattern = pat });
            const string Heavy = "heavy";
            foreach (var p in WeaponDesign.SlotPieces(Heavy, WeaponDesign.KitSlot.Barrel))
                Try($"barrel {p.Part}", new GunKit { Pattern = Heavy, Barrel = p.Part == "plain" ? "" : p.Part });
            foreach (var p in WeaponDesign.SlotPieces(Heavy, WeaponDesign.KitSlot.Splitter))
                Try($"splitter {p.Part}", new GunKit { Pattern = Heavy, Splitter = p.Part, Calibres = 5 }, 50);
            foreach (var p in WeaponDesign.SlotPieces(Heavy, WeaponDesign.KitSlot.Optic))
                Try($"optic {p.Part}", new GunKit { Pattern = Heavy, Optic = p.Part });
            foreach (var p in WeaponDesign.SlotPieces(Heavy, WeaponDesign.KitSlot.Ammo))
                Try($"ammo {p.Part}", new GunKit { Pattern = Heavy, Ammo = p.Part });
            foreach (var p in WeaponDesign.SlotPieces("shell", WeaponDesign.KitSlot.Ammo))
                Try($"shell ammo {p.Part}", new GunKit { Pattern = "shell", Ammo = p.Part });
            foreach (var p in WeaponDesign.SlotPieces(Heavy, WeaponDesign.KitSlot.Fitting))
                Try($"fitting {p.Part}", new GunKit { Pattern = Heavy, Fitting = p.Part });
            var auto = new WeaponDesign { Name = "auto", Size = 'S', Kit = new GunKit { Pattern = Heavy } };
            Console.WriteLine($"[pieces] auto-complete on a bare heavy gun put on: {string.Join(", ", auto.KitAutoComplete())}");
            Console.WriteLine($"[pieces] {pBuilt} of {pTried} build with a working gun");
            return fails;
        }
        if (arg != null && !arg.StartsWith("--") && !arg.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            // A file, or a folder of them (each checked, its blueprint printed after it).
            foreach (var file in Directory.Exists(arg) ? Directory.GetFiles(arg, "*.json").Order(StringComparer.Ordinal).ToArray() : [arg])
            {
                var d = WeaponDesign.FromJson(File.ReadAllText(file), out var why);
                if (d == null)
                {
                    Say(false, $"{file}: {why}");
                    continue;
                }
                var r = WeaponDesignCheck.Run(d);
                Show(d, r);
                Say(r.Ok, $"{d.Name}: {(r.Ok ? "builds and passes its checks" : r.Refused ?? "a check failed")}");
                if (r.Refused == null)
                    Console.WriteLine(d.Text(r.Depth));
            }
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
        // A turret has no size (brief 1): its guns (1 to 4) set the trunk; each gun at each count, each pivot kind with each gunhouse style.
        for (var n = 1; n <= WeaponDesign.GunsMost; n++)
            foreach (var gun in WeaponDesign.Guns)
                tried.Add(new WeaponDesign { Name = $"Try {n}x {gun}", TurretGuns = n, Gun = gun, Ready = n >= 2 });
        foreach (var kind in Enum.GetValues<PivotKind>())
            foreach (var style in Enum.GetValues<HouseStyle>())
                foreach (var n in new[] { 1, 2 })
                {
                    var band = WeaponDesign.PivotBand(kind);
                    tried.Add(new WeaponDesign { Name = $"Try {kind} {style} {n}", TurretGuns = n, Pivot = kind, House = style, Gunhouse = style != HouseStyle.None, ElevMin = band.Min, ElevMax = band.Max, SpacingCm = n == 2 ? 20 : 0 });
                }
        foreach (var n in new[] { 1, 2 })
            for (var seg = 1; seg <= WeaponDesign.MostSegments(n - 1); seg++)
                foreach (var loader in new[] { true, false })
                    foreach (var house in new[] { true, false })
                        tried.Add(new WeaponDesign { Name = $"Try {n}x {seg}{(loader ? " loader" : "")}{(house ? " house" : "")}", TurretGuns = n, Segments = seg, Loader = loader, Gunhouse = house, House = house ? HouseStyle.Slab : HouseStyle.None });
        // Sized pieces (Sean's answer Q5): a ring wider than the turret needs, up to the widest its plug takes, and a loader serving a share
        // of guns; each saved and read back (a sized field is written only when set).
        foreach (var n in new[] { 1, 2 })
        {
            var probe = new WeaponDesign { TurretGuns = n, Ready = n == 2 };
            var (least, most) = (probe.RingLeast(), probe.RingMost);
            foreach (var cm in new[] { (least + most) / 2 / WeaponDesign.RingStepCm * WeaponDesign.RingStepCm, most })
                foreach (var serves in new[] { 0f, n == 2 ? 3f : 0.5f })
                {
                    var d = new WeaponDesign { Name = $"Try {n}x ring {cm} serves {serves:0.#}", TurretGuns = n, RingCm = cm, Serves = serves, Ready = n == 2 };
                    var back = WeaponDesign.FromJson(d.ToJson(), out var why);
                    Say(back != null && why == null && back.ToJson() == d.ToJson() && back.RingPart() == d.RingPart() && back.LoaderPart() == d.LoaderPart(), $"{d.Name}: saved and read back the same, {d.RingPart()}{(why != null ? $" ({why})" : "")}");
                    tried.Add(d);
                }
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
        // Guns built from pieces (Sean, 2026-12-01): each pattern's bores and pieces, then sampled kits on both mounts; bore up means damage
        // up and rate down, a longer barrel more range (read off the built module, as the designer shows them).
        foreach (var pat in GunKit.CorePatterns)
        {
            Console.WriteLine($"[design] kit {pat}: pressed bores {string.Join(",", WeaponDesign.PressBoresMm(pat))} mm; turret {string.Join(",", WeaponDesign.KitBoresMm(WeaponMount.Turret, pat))} mm, hardpoint {string.Join(",", WeaponDesign.KitBoresMm(WeaponMount.Hardpoint, pat))} mm");
            foreach (var cat in new[] { PartCategory.Action, PartCategory.Feed, PartCategory.Muzzle })
                Console.WriteLine($"[design]   {cat}: {string.Join("; ", WeaponDesign.KitPieces(pat, cat).Select(x => $"{x.Part} ({x.About})"))}");
        }
        var kits = new List<WeaponDesign>();
        static string Short(string n) => n.Length > WeaponDesign.MaxName ? n[..WeaponDesign.MaxName].TrimEnd() : n;
        WeaponDesign Kit(string name, WeaponMount mount, char size, GunKit k) => new() { Name = name, Mount = mount, Size = size, TurretGuns = size == 'M' ? 2 : 1, Kit = k, Ready = mount == WeaponMount.Turret && size == 'M' };
        WeaponDesign KitMm(string name, WeaponMount mount, char size, GunKit k, int mm)
        {
            var d = Kit(name, mount, size, k);
            d.SetKitBore(mm);
            return d;
        }
        foreach (var pat in GunKit.CorePatterns)
            foreach (var mount in new[] { WeaponMount.Turret, WeaponMount.Hardpoint })
            {
                var bores = WeaponDesign.KitBoresMm(mount, pat);
                if (bores.Count == 0)
                {
                    Say(mount == WeaponMount.Hardpoint, $"kit {pat}: no bore fits a {mount}");
                    continue;
                }
                foreach (var size in new[] { 'S', 'M' })
                    foreach (var bore in bores.Distinct().Where((_, i) => i == 0 || i == bores.Count - 1 || i == bores.Count / 2).Distinct())
                    {
                        foreach (var barrels in new[] { 1, 2 })
                        {
                            var (lo, hi) = KitMm("", mount, size, new GunKit { Pattern = pat, Splitter = barrels == 2 ? WeaponDesign.TwinSplitter : "" }, bore).KitLengths();
                            foreach (var cal in new[] { lo, (lo + hi) / 2, hi }.Distinct().Where(c => c <= hi))
                                kits.Add(KitMm($"K{(mount == WeaponMount.Turret ? "T" : "H")}{size} {pat} {bore}mm {cal}cal x{barrels}", mount, size, new GunKit { Pattern = pat, Calibres = cal, Splitter = barrels == 2 ? WeaponDesign.TwinSplitter : "" }, bore));
                        }
                    }
                var pieces = new GunKit { Pattern = pat };
                foreach (var a in WeaponDesign.KitPieces(pat, PartCategory.Action).Take(4))
                    kits.Add(Kit(Short($"K{(mount == WeaponMount.Turret ? "T" : "H")} {pat} {a.Part}"), mount, 'S', new GunKit { Pattern = pat, Action = a.Part }));
                foreach (var f in WeaponDesign.KitPieces(pat, PartCategory.Feed).Take(3))
                    kits.Add(Kit(Short($"K{(mount == WeaponMount.Turret ? "T" : "H")} {pat} {f.Part}"), mount, 'S', new GunKit { Pattern = pat, Feed = f.Part }));
                foreach (var m in WeaponDesign.KitPieces(pat, PartCategory.Muzzle).Take(3))
                    kits.Add(Kit(Short($"K{(mount == WeaponMount.Turret ? "T" : "H")} {pat} {m.Part}"), mount, 'S', new GunKit { Pattern = pat, Muzzle = m.Part, Optic = "Gun Scope", Charge = 150 }));
            }
        foreach (var ready in new[] { WeaponDesign.ReadyLeast, 0.4f, WeaponDesign.ReadyMost })
            kits.Add(new WeaponDesign { Name = $"KTM ready {ready:0.0}", Size = 'M', TurretGuns = 2, Kit = new GunKit(), Ready = true, ReadyX = ready });
        var kitBuilt = 0;
        var kitResults = new Dictionary<string, WeaponDesignCheck.Result>();
        foreach (var d in kits)
        {
            var back = WeaponDesign.FromJson(d.ToJson(), out var why);
            Say(back != null && back.ToJson() == d.ToJson() && (why != null || back.Text(1.25) == d.Text(1.25)), $"{d.Name}: saved and read back the same");
            var r = WeaponDesignCheck.Run(d);
            Show(d, r);
            kitResults[d.Name] = r;
            if (r.Ok)
                kitBuilt++;
            if (r.Ok && d.Mount == WeaponMount.Turret)
                Say(d.TurretDepth() >= r.Depth - 1e-3, $"{d.Name}: a ship's socket for it is cut {d.TurretDepth():0.00} m deep unbuilt (built, it needs {r.Depth:0.00}; reach {d.TurretReach():0.00}, trunk {d.Trunk}, segs {d.Segments}, ring {d.RingAcross}, loader {d.Loader} {d.LoaderServes})");
            if (r.Ok)
                foreach (var g in r.Guns)
                    Say(g.Damage > 0 && g.Rpm > 0 && g.Mag > 0 && g.Range > 0 && g.Problem.Length == 0, $"{d.Name}: {g.Name} {g.Damage:0} dmg, {g.Rpm:0} rpm, {g.Range:0} m, {g.Mag} a load{(g.Problem.Length > 0 ? $" ({g.Problem})" : "")}");
        }
        Console.WriteLine($"[design] {kitBuilt} of {kits.Count} kits build and pass their checks");
        Say(kitBuilt > kits.Count / 2, "most kits build");
        // The laws: the same kit at a bigger bore hits harder and fires slower; at more calibres it reaches further.
        foreach (var pat in GunKit.CorePatterns)
        {
            var all = WeaponDesign.KitBoresMm(WeaponMount.Hardpoint, pat);
            if (all.Count < 2)
                continue;
            var bores = KitMm("", WeaponMount.Hardpoint, 'S', new GunKit { Pattern = pat, Calibres = 6 }, all[0]).KitBoresTaken(); // (a hardpoint made to its gun: the bores its biggest plug takes, brief G1)
            WeaponDesignCheck.GunLine? Line(int bore, int cal)
            {
                var d = KitMm("law", WeaponMount.Hardpoint, 'S', new GunKit { Pattern = pat, Calibres = cal }, bore);
                d.KitClampBarrel(); // (a big bore's shortest barrel is longer than a fine one's)
                return WeaponDesignCheck.Run(d) is { Ok: true, Guns.Count: > 0 } r ? r.Guns[0] : null;
            }
            var (small, big) = (Line(bores[0], 6), Line(bores[^1], 6));
            Say(small is { } a && big is { } b && b.Damage > a.Damage && b.Rpm < a.Rpm, $"kit {pat}: {WeaponDesign.BoreWords(bores[0])} {small?.Damage:0} dmg {small?.Rpm:0} rpm, {WeaponDesign.BoreWords(bores[^1])} {big?.Damage:0} dmg {big?.Rpm:0} rpm: a bigger bore hits harder and fires slower");
            // (the ends of the lattice: the finest bore has a sane load, rate and damage (a fine bore's numbers keep moving: under 1 damage, past 3600 rpm), and one past every seat says it needs a larger mount)
            Say(small is { } f && f.Damage > 0 && float.IsFinite(f.Rpm) && f.Rpm > 0 && f.Mag > 0 && float.IsFinite(f.Range) && f.Range > 0, $"kit {pat}: the finest bore, {WeaponDesign.BoreWords(bores[0])}: {small?.Damage:0.###} dmg, {small?.Rpm:0} rpm, {small?.Mag} a load, {small?.Range:0} m");
            var widest = WeaponDesign.PressBoresMm(pat)[^1];
            if (widest > bores[^1])
            {
                var giant = KitMm("giant", WeaponMount.Hardpoint, 'S', new GunKit { Pattern = pat }, widest);
                Say(giant.Refusal() is { } gw && (gw.Contains("needs a larger mount") || gw.Contains("no barrel fits") || gw.Contains("outgrows")), $"kit {pat}: a {WeaponDesign.BoreWords(widest)} bore on a hardpoint: {giant.Refusal()}");
            }
            var (lo, hi) = KitMm("", WeaponMount.Hardpoint, 'S', new GunKit { Pattern = pat }, bores[0]).KitLengths();
            var (shortB, longB) = (Line(bores[0], lo), Line(bores[0], Math.Min(hi, 12)));
            Say(shortB is { } s1 && longB is { } l1 && l1.Range > s1.Range, $"kit {pat}: {lo} calibres {shortB?.Range:0} m, {Math.Min(hi, 12)} calibres {longB?.Range:0} m: a longer barrel reaches further");
        }
        var built = 0;
        foreach (var d in tried)
        {
            var r = WeaponDesignCheck.Run(d);
            Show(d, r);
            if (r.Ok)
                built++;
            if (r.Ok && d.Mount == WeaponMount.Turret) // (the depth a ship's socket is cut to, worked out unbuilt: never shallower than the built one)
                Say(d.TurretDepth() >= r.Depth - 1e-3, $"{d.Name}: a ship's socket for it is cut {d.TurretDepth():0.00} m deep unbuilt (built, it needs {r.Depth:0.00}; reach {d.TurretReach():0.00}, trunk {d.Trunk}, segs {d.Segments}, ring {d.RingAcross}, loader {d.Loader} {d.LoaderServes})");
        }
        Console.WriteLine($"[design] {built} of {tried.Count} choices build and pass their checks (a refused one says why: the designer shows it)");
        Say(built > 0, "some choices build");
        Console.WriteLine($"weapon-design: {fails} failure(s)");
        return fails;
    }
}
