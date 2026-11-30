# 11. Cross-cutting concerns: protocol, saves, performance, testing, risks and open questions

This section brings together the system-wide contracts shared across all four features (Spider Saboteur shell, Service Network interiors, Hull Cabinets, and Ship Logistics). It provides the append-only protocol table, the save-file inventory, the per-feature CPU and allocation budget against the 8 ms / 60 Hz ceiling, the hand-test plan, a ranked risk register, and the consolidated open questions list.

Everything marked **checked** was verified in the attached repository files as of 2026-11-30 (protocol 515). Anything not present in the attached files is marked UNVERIFIED.

## 11.1 Protocol table (append-only, starting from `ProtocolVersion = 515`)

Every wire change and every change that alters the elements generated from a Ship Designer file bumps `ServerBrowser.ProtocolVersion` by 1 and adds a comment line to the history above it. When two parallel tracks merge, the second branch renumbers to `main + 1`. All enum additions go strictly at the end of their lists.

### Planned `ProtocolVersion` bumps

| Seq | Phase | Bump | Wire / deterministic build changes |
| --- | --- | --- | --- |
| 1 | A1 (Spider frame, modules, pod, chair) | +1 | `Shells.json` frame 5 (`Spider`), modules 13–18 (`Spider Leg Bank`, `Stinger Limb`, `Cutter Laser`, `Punch Ram`, `Spider Battery`, `Spider RC Engine`), slot 7 (`core`), `ShellModuleKind` +6 values, `Msg.Shell` +1 kit byte, `CfgKey.ShellKit3`, `CfgKey.ShellFuel`, `CActKind.ShellLink`. |
| 2 | B1 (Network data & routing) | +1 | `ShipDesign` `"network"` JSON block and deterministic `DesignNetwork.Route` node/edge indices (0..127). |
| 3 | A2 (Spider surface walking) | +1 | `Snapshot.WriteOwn` +2–5 bytes (`Cling`, `LegsLost`, optional `RideClimbUp` 3 bytes) when `ShellFrames.Clings(frame)`. |
| 4 | B2 (Network pieces & cables) | +1 | New `DesignService` elements/leaves (`FlapValve`, `TubeGate`, ducts, crawlways, cables), `CBody` appends `EdgeCut` + `ColumnUnplugged` bytes, `Msg.NetworkCut` (6 bytes). |
| 5 | A3 (Spider cutter, holes & crawl) | +1 | `Msg.ShellCut` (10 bytes, <= 2 Hz), `Msg.SkinCut` (add/remove design skin cut), `Msg.SpiderCrawl` (22 bytes, reliable), 1 spare bit in player snapshot for mid-crawl joiners. |
| 6 | B3 (Hull cabinets & crew fix) | +1 | `LeafRole` on door leaves, `DesignCabinets` elements, `Msg.CabinetState` (9 bytes), `CActKind.CabinetFit`. |
| 7 | A4 (Spider UI, keybinds, stingers, counterplay) | +1 | `InputCmd` optional `byte ShellButtons` (5 bits), `Msg.SpiderEvent` (7 bytes), `Msg.SpiderHud` (7 bytes, <= 4 Hz to wearer), `Hull Contact Sensor` piece/part, `Msg.SkinCut` remove op for welded patches. |
| 8 | B4 (Service Shells on network) | +1 | `Msg.NetShells` (<= 67 bytes per nearby ship on change/join), `CActKind.NetworkRounds`, `CActKind.ShellLinkPanel`. |
| 9 | B5 (Ship logistics) | +1 | `Msg.Logistics` (carrier spawn 12–30 bytes; stock delta <= 2 Hz), Smart terminal chute delay, weapon ready-box gating. |

### Appended enum indices (must never be reordered)

| Enum / list | Current tail (protocol 515) | Appended entries (in merge order) |
| --- | --- | --- |
| `Shells.json` `frames[]` | `4: Service` | `5: Spider` |
| `Shells.json` `modules[]` | `12: Sprayer Arm` | `13: Spider Leg Bank`, `14: Stinger Limb`, `15: Cutter Laser`, `16: Punch Ram`, `17: Spider Battery`, `18: Spider RC Engine` |
| `Shells.json` `slots[]` | `5: rightLeg` | `6: core` (optional for bipeds; required for Spider) |
| `enum ShellModuleKind : byte` | `6: Tool` | `7: LegBank`, `8: Stinger`, `9: Laser`, `10: Punch`, `11: Battery`, `12: Engine` |
| `enum Msg : byte` | `Intel` (checked in section 01) | `NetworkCut`, `ShellCut`, `SkinCut`, `SpiderCrawl`, `CabinetState`, `SpiderEvent`, `SpiderHud`, `NetShells`, `Logistics` |
| `enum CActKind : byte` | (UNVERIFIED last value) | `ShellLink`, `CabinetFit`, `NetworkRounds`, `ShellLinkPanel` |
| `enum CfgKey` | (UNVERIFIED last value) | `ShellKit3`, `ShellFuel` |

At every merge, every flags byte (`Cling`, `ShellButtons`, `EdgeCut`, `ReadyStock.Flags`, `NetShellDot.Flags`, `PartShort.Flags`, `LeafRole`) and `(byte)` cast must be audited by hand so two branches never claim the same bit.

## 11.2 Save files and persistence

No new save file is created by any of the four features, so `SavePaths.SaveFiles`, `SavePaths.SaveFolders`, `tools/package.ps1`, `tools/MIGRATING.md` and `.gitignore` remain unchanged (the commit hook will not trip). All new data rides existing files, written atomically with `.bak` backups. There is no backwards compatibility requirement for old saves, though pre-B1 Ship Designer files auto-route their network on load.

| Save container | New data stored | Size / cap | Behaviour on missing data (old design/save) |
| --- | --- | --- | --- |
| **Ship design JSON** (`Constructs/Designs/*.json`) | `"network"` (overrides, nodes, edges); `"cabinets"` (per-column fills, fronts, `cutToHull`, finish) | ~8–15 KB text per frigate | Auto-routes network on load; 0 cabinets. |
| **World save: body record** (`WorldSaveBodies`) | `EdgeCut[<=128]`, `ColumnUnplugged[<=64]`, `CabinetState[]` (4 B/fill), `NetShellDot[8]` (256 B) + `AutoRounds`, `ReadyStocks[32]` + `Carriers[9]` (~450 B), `SkinCuts[<=16]` + `ExtraWays[<=8]` (~600 B), `PartShort[<=128]` (world-level) | ~1.5 KB per designed ship | Defaults to intact cables, full ready stocks, docked shells, 0 skin cuts. |
| **World save: part settings** (`CPart` config) | `CfgKey.ShellKit3`, `CfgKey.ShellFuel`, `CfgKey.Hole` (existing) | 4–8 B per shell/pod | `ShellKit3 = 0` (frame default), `ShellFuel = 250` for new RC Engine parts. |
| **World save: world section** (`WorldSaveWriter`) | Active `ShellCut` rings/scorch marks (40 B each, cap 64); per-player `SuitLeakTicks` (u16) | <= 2.6 KB per world | Empty list / 0 leak. |
| **Settings / Keybinds** (`Keybinds` file) | 6 `Spider*` actions + `ShellLink`, plus `KeepHorizonLevel` boolean | ~120 B | Filled with defaults (`LMB`, `RMB`, `G`, `B`, `V`, `E`, `L`, `false`). |
| **Static data tables** (`Constructs/*.json`) | `Shells.json` (extended), `Cabinets.json` (new), `Logistics.json` (new), `Service.json` (extended), `Assembling.json` (extended), `Categories.json` (extended) | Read-only data next to exe | Refused at startup with a clear `REFUSED` log line if malformed. |

Transient state deliberately **not** saved: in-flight plug debris, mid-crawl animation progress (reloads at crawl start pose), mid-roll-over `Cling` state (reloads standing on the face it left).

## 11.3 Performance budget per feature

Hard limits (`code/CLAUDE.md`): **60 Hz fixed tick**, **<= 8.0 ms total server CPU per tick**, **0 bytes allocated per steady tick or per frame**. Per-body work must stay bounded regardless of ship size, and off-screen systems collapse to data points.

| Feature | Cadence | Server CPU (typical / worst case) | Client CPU / GPU | Per-tick alloc | Far-ship (> 400 m) cost |
| --- | --- | --- | --- | --- | --- |
| **Spider frame & power** (A1) | 6 Hz (`ShellTick` / 10 ticks) | < 0.002 ms / active spider | 6x two-bone IK per visible spider, capped at `ShellRigMax = 32` (~0.04 ms) | 0 B | 0 ms (part/pod data only) |
| **Spider surface walk** (A2) | 60 Hz per worn spider | ~0.04 ms / active spider (same as 1 riding player; smaller `Gather` radius `~1.0 m`) | Camera slerp + 3P sphere cast (~0.01 ms) | 0 B | 0 ms (parked = anchored data) |
| **Spider cutter & crawl** (A3) | 10 Hz cutter; 60 Hz crawl spline; 5 Hz `HolesWaiting` | < 0.005 ms / active cutter; hole rebuild capped at **2.0 ms** per 12 ticks | Hot-rim decal + sparks (~0.02 ms) | 0 B | 0 ms (air steps every 5 s) |
| **Spider HUD, stingers & counterplay** (A4) | 60 Hz active jab; 10 Hz `PartShort`; 1 Hz `SuitLeak`; event-driven sensor | < 0.01 ms total | `UiSpiderHud` ~18 ImGui draw calls (< 0.05 ms) | 0 B | 0 ms |
| **Network routing & cables** (B1, B2) | On design load / edit / cut event only | **0.000 ms** steady tick; < 0.015 ms on cut/splice BFS | Static merged mesh; emissive/confined lamps culled when `!InNetwork` | 0 B | 0 ms |
| **Hull cabinets** (B3) | 1 Hz wear/grime; on-change power/fluid aggregation | < 0.002 ms / ship | Static column meshes; animated leaves only when open | 0 B | Aggregated into 5 s timeline (< 0.001 ms) |
| **Service Shells on network** (B4) | 1 Hz staggered (`body.Id % 60`) | < 0.010 ms / nearby ship (8 dots); < 0.015 ms Dijkstra on task start | Visible duct shells interpolated client-side only within 8 m of grille | 0 B | **0 ms** (fast-forwarded on demand) |
| **Ship logistics** (B5) | 2 Hz staggered (`body.Id % 30`) | < 0.015 ms / nearby ship (9 carriers, 32 stocks); < 0.015 ms Dijkstra on dispatch | Instanced carrier/tote transforms (<= 9 per nearby ship) | 0 B | **< 0.001 ms** every 5 s (timeline rates) |
| **Combined total (4 active spiders + 8 nearby frigates + 20 far ships)** | — | **~0.40 ms steady / <= 2.50 ms during a queued hole rebuild** | **< 0.5 ms CPU** | **0 B** | **< 0.02 ms / 5 s** |

This leaves > 5.5 ms of server headroom per tick for physics, weapons, vehicles and AI on the 8 ms ceiling. Before and after any rendering or per-frame ticking PR, run `--bench --out` and `--bench-compare` on Karl's Windows PC (flagging any > 5% median fps drop).

## 11.4 Full test plan (hand tests and check commands, no new self-test sections)

Per project rules (`code/CLAUDE.md`): **do not add new sections to `SelfTest**`. Every phase is verified with existing or newly added CLI check commands, `--window-shot` visual inspections, multiplayer runs (`--net host` + `--net join:IP`), and throwaway `--save-dir` save/reload passes.

### CLI check commands

| Command | Features covered | Pass criteria |
| --- | --- | --- |
| `--gen-parts shell_parts --check` | A1, A4 | Zero refused parts, zero z-fighting errors, all boxes >= 16 mm. |
| `--check-construct-parts` | A1, B2, B3, B5 | Every blueprint builds cleanly; zero `REFUSED` lines in `callofslop.log`. |
| `--design-check <FILE> --network` *(new in B1)* | B1, B2, B3 | Zero Error checks on Zero Day cockpit window, New Horizon, Courier skiff, and a `stacked` design; <= 128 nodes/edges; deterministic hash. |
| `--design-check <FILE> --gaps --air` | A3, B2, B3, B4 | Run **before and after** every mesh PR on Karl's designs and New Horizon; zero new sky leaks, zero coplanar faces, compartments stay sealed across `FlapValve` and `TubeGate`. |
| `--ride-check <SHIP> --cling` *(extended in A2)* | A2 | Walks Spider over floor, wall, ceiling, convex hull edge and concave corner on a moving ship; zero lost-surface lapses; verifies 2 g hold and 5 g tear-off. |
| `--bench` / `--bench-compare` | All render/tick PRs | Run on Windows PC alone; <= 5% median fps regression, 0 per-tick allocations. |
| `--preview-shot "Spider Shell" --views iso,top` | A1 | Visual check of silhouette, orange knee/stinger accents, folded pod pose. |

### End-to-end hand-test scenarios (host + joined client, throwaway `--save-dir`)

1. **Spider lifecycle (A1–A4):** Build Spider (Laser + Battery) and Spider Shell Pod; link from Shell Control Chair; swap to Punch + RC Engine on Shell Gantry; toggle 1P/3P (`V`); walk onto hull exterior, over a convex edge onto a ceiling; cut a 0.3 m ring hole into a pressurised room; wait for pressure < 0.3 atm and press `E` to crawl through; sting a door panel (verify 20 s override), a machine (20 s disable), a cable (cut bit set), and a suited peer (60 s air leak); verify Hull Contact Sensor alarms on bridge; patch hole with Welder; take 1 killing hit and confirm wake in chair.
2. **Courier skiff end-to-end (B1–B5):** Lay out 16+16 cabinets in both game designer and WASM web designer; verify `BAT`/`FUL` firebreak and aisle checks; verify `O2 + SCR + FAN` supplies cabin air; link into a Service Shell via Engineer's panel; drop a Filter Cassette into `TLS` and watch the chase tube deliver it to `SCR`; unplug one `BAT` column from the chase and confirm only that column goes offline.
3. **Zero Day combat logistics & crew stress test (B2–B5):** Walk NPC crew past cabinets and Wall Bay Sockets (verify zero racks pulled open); enter combat with `PDC fwd`, `PDC aft` and `Turret ring M` firing; cut keel `K24–K29` at frame 27; verify totes reroute via frame 14/33.5 risers; verify free NPC Engineer dispatches a Service Shell to splice the cut; assign Engineer to a station and verify shells remain docked; cut both routes and verify `PDC aft` stops at 0 ready cans.
4. **Persistence & far-ship test (all):** Save and reload mid-cut, mid-delivery, with docked Spiders, cut cables and partial cabinet fills; fly > 500 m away for 60 s and return to confirm far-ship timeline conservation.

## 11.5 Ranked risk register

| Rank | Risk | Feature(s) | Likelihood | Impact | Mitigation |
| --- | --- | --- | --- | --- | --- |
| 1 | **Runtime mesh/collider cutting on Ship Designer `Look` meshes** exceeds 2 ms rebuild budget or breaks `DesignParts` vertex ranges on 2048-hull ships. | A3 / A5 | High | High | Allow the scripted crawl-through (4.6) to pass finished `SkinCut` openings in Step 1 (scorch decal + air hole) immediately, decoupling playability from Step 2 real mesh cutting; run Step 2 rebuilds asynchronously if > 2 ms. |
| 2 | **Game vs web Ship Designer drift** (mesh builders, axis swap for `Stacked`, or `Mirror`/`Pair` tag copying). | B1, B2, B3 | Medium | High | Keep all data, routing, checks and mesh generation inside `Source/ShipDesigner`; test every PR on `along` + `stacked` + mirrored + paired designs in both editors; run `--gaps` before and after. |
| 3 | **Slot 7 (`core`) ripple across `ShellGantry`, `ShellModuleNodes` and `ConstructRenderShellRigs**` (UNVERIFIED readers of `SlotCount = 6`). | A1 | Medium | Medium | Grep every `SlotCount` and `ShellKit` reader before coding; if gantry/render refactor exceeds 1 day, fall back cleanly to Option B (4 back modules) before merging A1. |
| 4 | **Generalising `GripPart` to all surfaces exposes odd colliders / curved skin faceting** causing Spider camera jitter or edge snags. | A2 | High | Medium | Blend adjacent skin triangle normals < 35 deg, slerp camera up at 9 rad/s, enforce stop-at-edge fallback when the convex roll-over probe misses, and log probe failures. |
| 5 | **Air leak maths mismatch:** a 0.3 m hole vents a 30 m3 cabin to half pressure in 2.5 s (not ~60 s), and Life Support (0.6 kg/s) masks the 20 cm2 kerf. | A3 | Certain | Medium | Flag explicitly for Karl before tuning; keep exact choked-flow constant `119` so existing ship air physics stay untouched, and rely on Hull Contact Sensor + interior red glow for kerf warning. |
| 6 | **Crawlway and cabinet lighting pushing `ConstructLamps` GPU pass over budget** on large ships. | B2, B3 | Medium | Medium | Confine crawlway strip lights to 2.5 m range and cull them whenever `!InNetwork`; measure F9 "Constructs" GPU pass on Karl's PC on Zero Day. |
| 7 | **Biped assumptions outside `LegAnimator**` (hit zones, first-person arms, `ShellCrawlFilter`, step height 0.55 m) breaking Spider feel or hitboxes. | A1, A2 | High | Medium | Audit all `InShell` / `ShellFrame` callers; add per-frame `StepHeight` (0.15 m) and `SnapDown` (0.05 m) in `BodyScope`. |
| 8 | **Item duplication or loss across save/reload and store edits** in Ship Logistics. | B5 | Medium | Medium | Deduct from `ConstructStorage` atomically on dispatch and persist `Carriers[]` in the same `WorldSaveBodies` block; verify conservation in hand tests. |
| 9 | **Wire bit clashes on parallel merges** (two branches claiming the same bit or `ProtocolVersion`). | All | Medium | Medium | Enforce commit hook for `ProtocolVersion`; second merger renumbers; hand-audit every flags byte at merge. |
| 10 | **Brutal.ImGuiApi string allocations** in `UiSpiderHud` or `UiServicesMap`. | A4, B4 | Low | Medium | Use static pre-formatted ASCII lookup tables for percentages/tenths if `ReadOnlySpan<byte>` overloads are absent. |

## 11.6 Consolidated open questions (with defaults taken)

| # | Area | Question | Default taken in this plan |
| --- | --- | --- | --- |
| 1 | Spider | Power options architecture: 7th slot `core` vs 4 back modules vs 2 frames? | 7th slot `core` (fallback: 4 back modules). |
| 2 | Spider | Add a Tiny knot to `ModularEngine.json` now, or ship RC Engine as a standalone shell module part first? | Standalone module part first; Engine Kit Tiny knot later. |
| 3 | Spider | Speed: `0.25` (1.5 m/s dart matching mock-up) or `0.9` (5.4 m/s)? | `0.25` (1.5 m/s floor, 1.2 m/s wall/ceiling). |
| 4 | Spider | Charge model reconciliation between sections 02 and 04 (see `REVIEW-01-04.md`)? | Unified: Pack/Battery uses `ShellWork.Power` (Battery = 2x capacity = 6 plain-skin holes / 300 s beam); RC Engine burns `ShellFuel` (0.25 L, ~3 h idle) and recharges beam capacitor. |
| 5 | Spider | Move Punch ram onto the forward boom (satisfying "never cut under itself")? | Yes; both Laser and Punch use the 0.41 m forward boom. |
| 6 | Spider | Square 0.3 m hole with round scorch rim vs true circular hole geometry? | Square 0.3 m tunnel with round scorch rim; air area fixed at 0.0707 m2. |
| 7 | Spider | Accept 2.5 s half-pressure venting for a 30 m3 cabin, and Life Support masking the kerf? | Yes; Hull Contact Sensor + interior glow provide kerf warning. |
| 8 | Spider | Refuse crawl-through against > 0.3 atm outflow? | Yes. |
| 9 | Spider | Shuttle linking: Engineer's panel (`specs/cabinets.md` lean) vs cockpit seat `link: "ask"` (section 02)? | Engineer's panel for Service Shells on shuttles; optional `link: "ask"` on cockpit seats for Spider. |
| 10 | Spider | How does a player patch a punctured space suit? | 3 s with Welder or at Med bay / Airlock suit locker. |
| 11 | Spider | Terrain/cave-roof walking (A2b) in first release? | Deferred after A2a (constructs). |
| 12 | Network | Keep v13 crawlway dressing (starboard fuel pipe, valves/junction boxes every 2.5 m, gold lane lines)? | Yes, as detail-only geometry. |
| 13 | Network | Standard cross-sections (keel 0.9 x 0.8 m, duct 0.3 x 0.3 m, gauge 0.22 m, chase ~0.29 m)? | Adopted as fixed defaults. |
| 14 | Cabinets | Power board (`PDB`) role after v11 (plinth spine no longer carries power)? | Breaker panel for its wall stretch + shore-power inlet, one at each end of a run. |
| 15 | Logistics | Do guns stop firing when ready box hits 0? | Yes (makes a cut keel a real crisis). |
| 16 | Logistics | Hand-send room tube port (hospital style)? | Deferred; not in B5. |
| 17 | Logistics | Dedicated torpedo loading rail? | No; torpedoes (> 20 kg) stay cargo. |
