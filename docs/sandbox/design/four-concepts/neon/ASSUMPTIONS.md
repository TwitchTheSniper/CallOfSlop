# Assumptions and defaults taken

Every open question from the specs where a lean existed (or where an engineering default was needed to produce a complete, buildable plan) is consolidated here. None of these reopen Karl's fixed decisions from `PROMPT.md`.

## Spider Saboteur shell

1. **Six walking legs + two front stingers (8 limbs total):** adopted per the mock-up (`spider-mockup.html`) and `specs/spider.md` lean.
2. **Power architecture:** seventh shell slot `core` in `Shells.json` holding `Spider Battery` or `Spider RC Engine` (optional for biped frames). Fallback if gantry/rig audit exceeds 1 day: four back modules or a Spider-only `CfgKey.ShellCore` setting.
3. **Unified charge/fuel model:** `Cutter Laser` has `150 s` beam capacity alone; `Spider Battery` doubles it to `300 s` (`6` plain-skin holes) tracked in `ShellWork.Power`; `Spider RC Engine` burns `0.25 L` fuel (`CfgKey.ShellFuel`, ~3 h idle, refilled by hand) and recharges the beam capacitor at `1/4` beam rate.
4. **Tiny Engine Kit size:** `Spider RC Engine` ships as a standalone shell module part in A1 using Engine Kit visuals and `Shells.json` numbers; adding a formal `Tiny` knot to `Constructs/ModularEngine.json` is deferred to A5 so A1 does not block on press-lattice changes.
5. **Spider speed:** `speed: 0.25` in `Shells.json` (`1.5 m/s` floor dart matching the mock-up, `1.2 m/s` on walls/ceilings), not `0.9` (`5.4 m/s`).
6. **Own pod:** `Spider Shell Pod` and `Spider Flush Shell Pod` (Tiny class at scale `0.6`, half-width `0.21 m`, depth `0.33 m`), with a folded-height depth check added to `ConstructShellPod.Fits` so a Half Shell cannot dock inside it.
7. **Per-leg damage:** derived from the existing `LegL` / `LegR` wear bytes at thresholds `85`, `170`, `255` (`-15%` grip, `-10%` pace per lost leg) with no new wire bytes.
8. **Grip unit ("g"):** measured in `ShipGravity.PersonPull` felt-g units (`1 g = 9.81 m/s2`), matching the HUD readout so a `5 g` burn tears the Spider off steel (`4 g` grip).
9. **Punch ram on the boom:** moved onto the `0.41 m` forward boom alongside the Laser, enforcing Karl's hard rule that the Spider never cuts a hole under itself.
10. **Hole shape & air maths:** `0.30 m` square tunnel (`HullHoles` half-width/height `15 cm`) with a round scorch rim; air area fixed at `0.0707 m2` under the existing `119 * A` choked-flow constant (accepting the ~2.5 s half-pressure time in a 30 m3 cabin and Life Support masking the kerf).
11. **Crawl-through on Step 1 design skin:** scripted traverse (`2.4 s`, collision off, forced Prone `0.12 m` capsule) works on Step 1 `SkinCut` scorch openings immediately; refused against `> 0.3 atm` outflow; real `Look` mesh cutout geometry is deferred to A5.
12. **Doors cut by laser:** finished ring creates a crawl-through opening and `0.0707 m2` air way without cutting door-leaf mesh geometry.
13. **Plug debris:** short-lived visual debris body with one damage ray at spawn (`8 HP`), not a persistent carried item in A3.
14. **Stinger effects:** shorted door opens if closed or locks if open for `20 s`; shorted machine stops for `20 s` + `10 HP` damage; punctured space suit leaks its tank over `60 s` (patched in `3 s` with a Welder or at a Med bay / Airlock suit locker).
15. **Terrain/cave-roof clinging (A2b):** deferred after construct clinging (A2a).
16. **Camera roll:** rolls with the Spider's smoothed surface normal (`9 rad/s`) by default; `KeepHorizonLevel` is an opt-in setting.

## Service network

17. **Standard cross-sections:** keel crawlway `0.90 x 0.80 m` (v9 decision, superseding `1.0 m`), ducts `0.30 x 0.30 m` with `0.22 m` shell gauge, cabinet chase `~0.29 m`, mid-tier ledge `~0.15 m`, duct risers `0.40 x 0.40 m`, hoist risers `0.80 x 0.80 m`, riser rungs every `0.25 m`.
18. **v13 keel crawlway dressing:** fuel main to starboard, coolant main to port below cables, gold hand-wheel isolation valves and cable junction boxes every `2.5 m`, and two gold shell-lane lines are included as detail-only geometry (zero extra colliders).
19. **Tube gate at bulkheads:** adopted (drawn in v14) at every `FlapValve` node so logistics tubes never join two compartments.
20. **Manual cable splicing:** players can splice a cut cable by hand through a duct's hinged service hatch (`6 s`, `1` cable unit), matching a Service Shell's splice.
21. **Shuttle linking:** Engineer's panel (`CActKind.ShellLinkPanel`) is the default way to link to Service Shells on shuttles without a Shell Control Chair; cockpit-seat `link: "ask"` (`CActKind.ShellLink`) is optional for Spider launches.
22. **Wear trails & Half Shell cabinet pulling:** deferred beyond B4.

## Hull cabinets

23. **Power board (`PDB`) role:** breaker panel for its stretch of wall plus a shore-power inlet, placed at each end of a cabinet run (Karl's lean).
24. **Storage cabinet UI:** `STO`, `FOD`, and `TLS` open the existing `ConstructStorage` panel when interacted with.

## Ship logistics

25. **Empty ready boxes stop guns:** PDCs and turrets stop firing when their ready box hits `0` (prototype lean).
26. **Hand-send room tube ports:** deferred; not in B5.
27. **Torpedo loading:** torpedoes (`> 20 kg`) remain cargo moved by people or Half Shells; no separate torpedo loading rail.
28. **Far-ship threshold:** `400 m` from any player, matching `ShipRooms.Step` (`FarSeconds = 5 s`).

## Unverified codebase hooks (must be confirmed by grep before coding)

* Exact enum/file names for `KeybindAction` (`Source/App/Keybinds.cs`), `Eva.Vacuum` / `SuitOn`, `CrewNav`, `ConstructWeapons` ready-box feed, `ConstructHeat`, `ConstructFluid`, and `Service.json` loader.
* Whether `Brutal.ImGuiApi` exposes zero-allocation `ReadOnlySpan<byte>` text overloads (fallback: static pre-formatted ASCII string tables).
* Whether `DesignParts` merged `Look` meshes store per-element vertex ranges (needed only for A5 Step 2 real skin cutouts).
* Every reader of `ShellFrames.SlotCount` and `CfgKey.ShellKit0..2` across gantry UI and shell rig rendering.
