# Review of sections 01 to 04

This review audits `sections/01-overview.md` through `sections/04-spider-cutter-holes-crawl.md` against `PROMPT.md`, Karl's 2026-11-30 18:04 additions in `specs/spider.md`, the attached code, and internal consistency across sections.

## 1. Mistakes and contradictions

### 1.1 Section 01 contradicts Karl's 18:04 additions and Section 02

* **Where:** `01-overview.md`, sections 1.4 and 1.7.
* **What is wrong:** Section 1.7 lists `"Spider power options: Pack only; battery and RC engine deferred"` and `"Punch variant (ram): Deferred; laser only"`. Karl's additions at the end of `specs/spider.md` explicitly override earlier specs and require shipping **both versions (Laser and Punch)** and **both power options (Battery and RC Engine)**, plus first/third person views, bottom-left HUD, rebindable keybinds, and crawl-through animation.
* **Internal conflict:** Section 02 (`02-spider-frame-dock-chair.md`) already incorporates Karl's additions and specifies all six modules (`Cutter Laser`, `Punch Ram`, `Spider Battery`, `Spider RC Engine`), so Section 01 is stale relative to Section 02.
* **Fix:** Update Section 01.4 and 01.7 to include both versions, both power options, the HUD/keybinds/stingers phase (A4), and the crawl-through animation.

### 1.2 Incompatible power & charge models between Section 02 and Section 04

* **Where:** `02-spider-frame-dock-chair.md` (2.2.B) vs `04-spider-cutter-holes-crawl.md` (4.2).
* **What is wrong:**
* Section 02 models `Spider Battery` using `ShellWork.Power` (draining over `40 min` walking, `8x` while cutting = `300 s` of beam time) and says `RC Engine` burns fuel with **no power-cell drain**.
* Section 04 says the laser pack holds `3 plain-skin rings = 150 s of beam time`, `Battery` doubles it (`300 s`), and `RC Engine` recharges the pack at `1 s of beam per 4 s of running`.
* Section 02 also dropped "Pack only" by making `core` mandatory (`Spider Battery` default), whereas Section 04 still assumes a base pack capacity that Battery doubles.


* **Fix:** Unify on one model before A1/A3: `Cutter Laser` has a small internal capacitor (`150 s` beam when Pack-only; `300 s` when `Spider Battery` is fitted in `core`, tracked in `ShellWork.Power`); `Spider RC Engine` burns `ShellFuel` (`0.25 L`) and recharges `ShellWork.Power` continuously in the field (at `1/4` beam rate, so heavy armour cuts pause briefly to recharge rather than requiring a pod trip).

### 1.3 Shuttle linking contradiction between Section 01 and Section 02

* **Where:** `01-overview.md` (1.7) vs `02-spider-frame-dock-chair.md` (2.2.F).
* **What is wrong:** Section 01.7 (following `specs/cabinets.md`) takes `"Through the Engineer's panel"` as the default for linking on a shuttle. Section 02.2.F overrides this with a cockpit seat key `"link": "ask"` (`CActKind.ShellLink`) and calls the Engineer's panel an "alternative".
* **Fix:** Reconcile explicitly: use the **Engineer's panel** (`CActKind.ShellLinkPanel`, section 09) for Service Shells on shuttles (where the Services Map already lives), and keep optional `link: "ask"` on cockpit seats (`CActKind.ShellLink`) if pilots also want to launch a Spider from the helm.

### 1.4 Section 03 misses the already-verified capsule height vs 0.3 m hole conflict

* **Where:** `03-spider-surface-walking.md` (3.7 "Capsule shape").
* **What is wrong:** Section 03.7 writes `check World.PlayerHeight * 0.2 (UNVERIFIED value)` to see if the capsule fits a 0.3 m hole. Both Section 02.1 and Section 04.1 already checked `World.PlayerHeight = 1.8f`, making the standing capsule `0.36 m` tall—which **does not fit** a `0.30 m` hole.
* **Fix:** Note in Section 03.7 that the standing capsule is `0.36 m` and that passing a `0.30 m` hole relies on Section 04's scripted Prone traverse (`0.12 m` capsule height).

### 1.5 Section 04 Step 1 unnecessarily blocks crawl-through on Ship Designer skin

* **Where:** `04-spider-cutter-holes-crawl.md` (4.4 "Step 1, scorch ring and air only").
* **What is wrong:** Section 04.4 states `"No geometry changes, so the drone cannot pass"` in Step 1, turning Step 1 into a half-working stopgap until real skin mesh cutting (Step 2) lands.
* **Why this is a mistake:** Section 04.6 already makes the crawl-through a **scripted traverse with body collision turned off**! Therefore, a finished `SkinCut` record (even with only a scorch-ring decal and an air hole) can immediately qualify as a crawl-through opening in Step 1. Players get the full sabotage loop (cut -> crawl inside -> sting -> open airlock) in A3 without waiting for high-risk merged-mesh cutting.
* **Fix:** Allow `SpiderCrawl` to accept any finished `SkinCut` record in Step 1, and treat real visual skin cutout geometry (Step 2) as a visual/physical polish step rather than a gameplay blocker.

### 1.6 Minor inaccuracies

* **Section 01.3 (Edge classes table):** Describes `Ledge` as `"Top of a cabinet run | Open"`. Per `specs/cabinets.md`, the `Ledge` is the `~0.15 m` upper road **behind the shallower mid tier**, not on top of the run.
* **Section 01.5 (Cable cut state):** Mentions `1 byte per edge` but omits per-column unplugging (`ColumnUnplugged`), which is required by Karl's v11/v12 rule that unplugging or cutting one cabinet column's rear plug does not take out the whole run.
* **Section 03.1 (`speed` multiplier):** Marks how `frame.Speed` multiplies `World.WalkSpeed` as `UNVERIFIED`, even though Section 02.1 already checked it (`ShellMoveMult = wear share * frame.Speed * World.WalkSpeed`).

## 2. Missing items in sections 01 to 04

* **Section 02 — RC Engine audio & smoke:** Mentions `noise: 3` and "+z pipe smoke" in passing, but omits how the engine's RPM (`6,000` idle / `15,000` cut / `22,000` dart) drives client sound pitch and smoke puff cadence, and how it syncs (derived client-side from speed + cutting state, zero extra wire bytes).
* **Section 03 — Concave snap visual smoothing:** Section 03.2 step 7 snaps `RideUp = n` in 1 tick on concave floor-to-wall transitions while rolling over at `9 rad/s` on convex edges. It should explicitly require the same render-side `9 rad/s` slerp on the local third-person Spider rig so the drone doesn't teleport-rotate at inside corners.
* **Section 04 — Emerge fallback when cutting into a tall void:** In 4.6 (`Emerge`), if the Spider cuts from outside into a room where the floor is > 0.6 m below the hole and the inner skin face is curved or thin, the landing probe needs an explicit fallback: cling directly to the inward normal of the pierced surface (`-Normal`), so the Spider can always emerge onto the inside wall even high up a 3 m bulkhead.
* **Section 04 — Door leaf crawl-through simplification:** Section 04.4 proposes a special `"passable to Spider-scale bodies only"` collision flag on door leaves. That is unnecessary complexity: treat a finished ring on a door leaf as a `SkinCut` / `ShellCut` qualifying opening for the scripted `SpiderCrawl` traverse instead.

## 3. Over-scoped or risky items to trim

* **Section 02 — Slot 7 (`core`):** Changing `ShellFrames.SlotCount` from 6 to 7 touches every biped shell, `ConstructGantry`, `ShellModuleNodes`, `Msg.Shell`, and `ConstructConfig` (`ShellKit3`). If the pre-coding grep shows more than a day of ripple across unverified gantry/rig files, Option B (4 back modules or a single `CfgKey.ShellCore` setting on Spider-only parts) is far safer and avoids widening `Msg.Shell` for every biped shell.
* **Section 03 — Phase A2b (terrain / cave roofs):** Correctly deferred, and should remain strictly out of A2a so `WriteFast` is not burdened with a new world-space `ClingUp` kind byte before construct clinging is proven.
* **Section 04 — Real mesh cutting on Ship Designer `Look` meshes (Step 2):** Highest-risk item across all four features. With the Step 1 scripted crawl-through fix above, Step 2 should be explicitly moved to A5 (after A4 and B5) rather than blocking A3.
