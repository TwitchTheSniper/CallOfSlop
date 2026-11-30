# 5. Spider shell, part 4: HUD, keybinds, stingers and counterplay

This section finishes the Spider Saboteur shell. It covers Karl's additions for the bottom-left HUD and rebindable keybinds, the front stinger limbs and their effects on people, suits, cables, machines and door panels, and the counterplay systems (the hull contact sensor, welded hole patches and audio cues). It builds on sections 02 to 04 and shares the cable cut state with section 07.

Everything marked **checked** was read in the attached code on 2026-11-30 (protocol 515). Anything not present in the attached files is marked UNVERIFIED.

Units: metres, seconds, kilograms. Gravity is `World.Gravity = 18 m/s2` (mover) and `ShipGravity.G = 9.81 m/s2` (felt). Simulation is 60 Hz (`World.TickRate = 60`), server tick budget is at most 8 ms CPU, and steady ticks and frames allocate nothing. All player-visible text is ASCII.

## 5.1 What exists today

| Thing | Where | State |
| --- | --- | --- |
| Shell link overlay | `Source/UI/UiShellLink.cs` (checked) | Draws the helmet drop and link lamps on `ImGui.GetForegroundDrawList()` with `AddRectFilled` and `AddCircleFilled`. Returns early when `PauseOpen |
| Keybinds | `Source/App/Keybinds.cs` (UNVERIFIED) | Stores rebindable action keys in a save file listed in `SavePaths.SaveFiles`. Player input is sampled into `InputCmd` each tick. |
| Melee stats | `Source/Zombies/MeleeStats` (UNVERIFIED) | Weapon builder melee data (reach, stroke time, damage), reused by Sandbox. |
| Shell wear and hit zones | `Game/GameShellWear.cs`, `ShellWear.Works = 8` (checked in section 02) | Hits to an arm or leg wear `LegL/LegR/ArmL/ArmR` (0 new to 255 failed); only 25% of limb hit damage reaches shell health. |
| Suit air | `Eva` (UNVERIFIED) | Tracks whether a player is in vacuum (`Eva.Vacuum`) and their suit oxygen reserve. No suit-puncture leak state exists today. |
| Machine disable and doors | `ConstructPower`, `ConstructDoor`, `ConstructLinks` (UNVERIFIED) | Parts have `onBreak: "disable"`; doors have open/closed/locked state and panels; links connect power and logic. No temporary short-circuit state exists today. |
| Ship alarm panel | `UiCommand` / ship alarm log (UNVERIFIED) | Receives room venting alarms from `RoomAir.Alarm`. No hull contact sensor exists today. |
| Hole patching | `HullHoles.cs`, `ConstructEdits` (checked in section 04) | No welder patch path exists yet for removing tunnels or restoring `CfgKey.Hole`. |

## 5.2 Spider HUD (bottom-left)

Karl's requirement (2026-11-30): the Spider gets its own HUD on the bottom-left of the screen showing charge, heat, grip, cut progress, version and power.

### Visibility and lifecycle

New partial file `Source/UI/UiSpiderHud.cs`, called from the main HUD pass right after `DrawShellLink`:

* Drawn only when `me.InShell && ShellFrames.Of(me.ShellFrame).Rig == ShellRigKind.Spider && !PauseOpen && !MenuOpen && !game.ShellLinkView(...)`.
* Never captures the mouse and never blocks input, so it does not enter the Esc close chain.
* Resets any local smoothing values (smoothed bar fill, warning flash timer) inside `SandboxLocalReset`.

### Layout and readouts

Anchored to `(16 * _scale, size.Y - 16 * _scale)` growing upward, fixed panel width `248 * _scale` px, dark translucent backing `rgba(14, 17, 21, 210)` with a 1 px border `rgba(75, 80, 88, 220)`.

| Row | Label (ASCII) | Source | Visual |
| --- | --- | --- | --- |
| 1 (header) | `SPIDER [LASER | BATTERY]` (or `PUNCH`, `ENGINE`) | `ShellFrames.Worn(me)` back and core module kinds | Tag pill; amber border when `ENGINE` is running loud |
| 2 (power) | `CHARGE 74%` or `FUEL 0.18 L` | Battery: `100 - (Wear[Power] * 100 / 255)`; Engine: `ShellFuel / 1000f` | Bar: cyan above 30%, amber 10-30%, red below 10% |
| 3 (thermal / air) | Laser: `HEAT 42%` (or `COOLING` when locked out); Punch: `AIR 85%` | `ShellCutter.ClientHeat` (0..1) or `ClientAir` (0..1) | Bar: grey-white below 60%, orange 60-85%, pulsing red above 85% |
| 4 (grip) | `GRIP 4.0g / 1.2g [STEEL]` | `GripG[class] * (1 - 0.15 * LegsLost)` vs `away / G`; class tag `STEEL`, `ROCK`, `GLASS` | Bar showing margin (`away / grip`). Turns red above 80% load; shows `TORN OFF` or `ANCHORED` when applicable |
| 5 (cutter) | `CUT RING 68%` / `ANCHORING 1.2s` / `PIERCING` / `TAB` / `PUNCH 14/24` | `ShellCutter.ClientStage`, `DoneMm / 942f` | Shown only while boom is deployed or a cut is active; green flash on `HOLE OPEN` |
| 6 (key hints) | `[LMB] CUT  [V] STING  [G] ANCHOR  [B] BOOM  [C] VIEW  [E] CRAWL` | Current rebound key names from `Keybinds` (ASCII) | Muted grey; `CRAWL` highlights gold when facing a passable hole within 0.5 m |

If the Spider loses legs (`LegsLost > 0`), a compact indicator `LEGS 5/6 (-15% GRIP)` appears between rows 4 and 5. If the surface cannot be cut or a crawl is refused, a 3 s red notice line replaces row 6 (for example `CANNOT CUT: REACTOR` or `TOO MUCH AIR COMING OUT`).

### Zero-allocation rendering

Following `UiShellLink.cs`, `UiSpiderHud.cs` allocates nothing per frame:

* Pre-allocated `char[64]` scratch buffer and `byte[96]` UTF-8 scratch buffer as instance fields on `Ui`.
* Numbers formatted via `int.TryFormat` / `float.TryFormat` into the scratch span and passed to ImGui text draw calls via `ReadOnlySpan<byte>` (UNVERIFIED exact overload in `Brutal.ImGuiApi`; fallback is a pre-built static lookup table for integer percentages `0%`..`100%` and tenths `0.0g`..`9.9g`, which guarantees zero allocations regardless of ImGui wrapper signature).
* All bars and outlines use `AddRectFilled` and `AddRect` on the foreground draw list.

## 5.3 Rebindable keybinds

Karl's requirement: keybinds for all Spider actions, stored in `Keybinds` so players can rebind them.

### Action table

Six new entries appended to `KeybindAction` (UNVERIFIED enum name in `Source/App/Keybinds.cs`):

| Action id | Display label (ASCII) | Default key | Input type | Behaviour |
| --- | --- | --- | --- | --- |
| `SpiderCut` | `Spider: Cut / Punch` | `LMB` (Mouse0) | Hold | Anchors and runs Ring cut (or Punch stitch) when still; runs Line cut while walking |
| `SpiderSting` | `Spider: Sting` | `RMB` (Mouse1) | Press | Fires a stinger jab forward (0.6 s stroke); refused while anchored or crawling |
| `SpiderAnchor` | `Spider: Anchor` | `G` | Toggle | Clamps all 6 feet (`Cling` state 3, speed 0, boom auto-ready) without starting the beam |
| `SpiderBoom` | `Spider: Extend Boom` | `B` | Toggle | Manually slides the telescoping boom out/in to inspect cut placement ahead of the nose |
| `SpiderView` | `Spider: Switch View` | `V` | Press | Toggles first-person optics view and third-person spider camera (`ThirdPerson` "spider" context) |
| `SpiderCrawl` | `Spider: Crawl Through` | `E` | Press | Triggers the 144-tick scripted hole traverse (section 4.6) when facing a qualifying opening |

Note on `SpiderLink` (shuttle seats with `link: "ask"` from section 02): bound as a seventh general shell key `ShellLink` (default `L`, ASCII label `Shell: Link from Seat`), outside the Spider-only group.

### Input wire encoding

`SpiderView` is local-only and never goes on the wire. The other five actions are server-authoritative:

* `InputCmd` already carries a trailer byte for extra buttons (used by `MagBoots`, protocol 449).
* Add one new trailer byte `byte ShellButtons` to `InputCmd` (present only when `ShellButtons != 0`, gated by 1 bit in the existing command flags byte, or always 1 byte appended for shell wearers):
* Bit 0: `Cut` (held)
* Bit 1: `Sting` (edge-triggered press)
* Bit 2: `Anchor` (edge-triggered toggle)
* Bit 3: `Boom` (edge-triggered toggle)
* Bit 4: `Crawl` (edge-triggered press)
* Bits 5-7: spare


* Cost: 0 to 1 byte per client tick. `ProtocolVersion` bumped once for the Spider UI/input/stinger phase.
* Conflict handling: while `me.InShell && Rig == Spider`, `SpiderCut` and `SpiderSting` intercept `LMB`/`RMB` before weapon fire or tool use (unless the player swapped the stingers for a Grip Arm or Welder Arm on the Gantry, in which case `LMB` uses the fitted tool and `SpiderCut` only runs when bound to another key or when the boom is extended via `SpiderBoom`).

## 5.4 Stinger limbs

The Spider's two front limbs (`leftArm`, `rightArm`) hold `Stinger Limb` modules (`ShellModuleKind.Stinger`, index 14 in `Constructs/Shells.json`). They fold like a mantis under the head while walking, rear up to jab forward, and carry copper electrodes in hardened tips.

### Rules and gating

* Requires at least one `Stinger Limb` fitted (`frame.Find(ShellModuleKind.Stinger) != null`). If both arms were swapped for a Grip Arm or Welder Arm on the Shell Gantry, `SpiderSting` is refused with `NO STINGER FITTED`.
* Cannot sting while anchored (`Cling` state 3), while cutting (`ShellCutter` active), while crawling (`Crawling`), or when Battery charge is 0 (`Wear[Power] == 255`).
* If one stinger arm's actuator is failed (`Wear[ArmL] == 255` or `Wear[ArmR] == 255`), the remaining stinger still works, but stroke cooldown doubles from 0.6 s to 1.2 s. If both are failed, refused with `STINGERS DAMAGED`.

### State machine (server authoritative, `Game/GameShellStinger.cs`)

Per-player struct in a fixed `StingerRun[256]` array (zero allocations):

| State | Ticks | Behaviour |
| --- | --- | --- |
| `Idle` | - | Limbs folded under head (walking pose) |
| `Rear` | 0 to 8 (0.13 s) | Drone pitches nose up 15 deg (`body.rotation.z`), front limbs raise |
| `Jab` | 8 to 14 (0.10 s) | At tick 10 (peak extension), server casts one ray from the Spider's optics eye along aim direction for **0.35 m** (radius 0.03 m sphere cast). Applies target effect once. Emits `StingerZap` audio/spark event. |
| `Recover` | 14 to 36 (0.37 s) | Limbs fold back; total stroke time **0.60 s** (36 ticks). Returns to `Idle`. |

Numbers (`reach: 0.35`, `stroke: 0.6`, `damage: 8`) are loaded from `Shells.json` and mirrored into a `MeleeStats` record so damage logging and hit feedback reuse the existing melee path.

## 5.5 Stinger target effects (host authoritative)

When the tick-10 cast hits a target on the server, the first matching rule applies:

| Target | Detection | Effect on host | Duration / recovery |
| --- | --- | --- | --- |
| **Network cable / bracket / plug panel** | Hit element is a `DesignService` cable run, junction box, or cabinet rear plug panel (section 07) | Sets bit 0 (Power) and/or bit 1 (Data) on that network edge's `EdgeCut` byte (or unplugs that single cabinet column if hitting its rear plug). Broadcasts `Msg.NetworkCut`. | Until spliced by a Service Shell or player with cable |
| **Construct power / logic link** (fallback when B2 is not present, or on non-design constructs) | Hit part has an active wire/link endpoint | Breaks the link via existing `ConstructLinks` unlink call. | Until rewired by hand |
| **Door panel / airlock control** | Hit part is a door, airlock door, or door switch (`ConstructDoor` / design `adoor`/`door`) | **Shorted:** toggles the door immediately (opens a closed/locked door, or locks an open door shut depending on current state: if closed, forces open; if open, forces shut and locked) and sets `ShortTicks = 1200` (20 s) during which automatic bulkhead closure and normal panel presses are disabled. Sparks drawn on the panel. | 20 s, then auto-recovers; or repaired early with a welder (2 s) |
| **Machine / system part** | Hit part has `power > 0` or role machine/engine/reactor/cabinet fill | **Shorted:** disables the machine for `ShortTicks = 1200` (20 s) and deals 10 HP damage (capped so a stinger alone never destroys a healthy heavy machine in one jab). | 20 s, then restarts |
| **Robot shell (worn or standing)** | Hit player `InShell` or standing shell part | Calls `ShellHit(victim, 8, hitPart)` using the existing hit-by-limb wear rule, damaging the struck limb actuator (`LegL/LegR/ArmL/ArmR`). | Until repaired with a spare actuator |
| **Person in a space suit** | Hit player wearing a suit (`!InShell && SuitOn`, UNVERIFIED exact flag) | **Suit puncture:** deals 2 HP damage and sets `SuitLeakTicks` (or `SuitLeakRate`) so the suit loses its remaining oxygen over **60 s** (`1/60` of full suit tank per second). HUD shows `SUIT LEAK - PATCH REQUIRED` and plays a faint hiss. | Until patched (welder / suit patch, 3 s) or the player reaches a pressurised room and removes/swaps suit |
| **Person without a suit** | Hit player, no suit | Deals **8 HP** damage and a brief 0.2 s shock screen-tint. | Normal healing |

### Shorted part storage

To avoid allocating per-part timers across thousands of parts, active shorts live in a fixed-size pool on `ConstructWorld`:

```csharp
struct PartShort // fixed array ShortPool[128] on ConstructWorld
{
    public ushort Body;
    public ushort Part;
    public ushort TicksLeft; // 0 = free slot, max 1200 (20 s)
    public byte Flags;       // bit 0: door forced open, bit 1: door forced locked
}

```

Stepped at 10 Hz (`StepEvery = 6`, decrementing `TicksLeft` by 6). When a machine or door ticks, it checks a 1-bit dirty flag on the construct (`c.HasShorts`) before scanning the pool (at most a handful of active entries). Zero allocations, O(active shorts).

## 5.6 Counterplay: contact sensor, hole patches and audio

The Spider is quiet and small, so defenders need concrete, realistic ways to detect and stop it.

### Hull Contact Sensor

A cheap defence piece that listens for vibrations through the hull plating:

* **Where:** added as a `PieceKind` in `DesignFittings.cs` (Ship Designer interior wall/hull piece, Group `"Systems"`, Socket `"interior"`) and as a standalone construct part in `ShellParts.cs` (`"Hull Contact Sensor"`, mass 2 kg, power 5 W, recipe: steel 2, copper 2, Circuit Board 1, 6 s, tier 1).
* **Coverage:** monitors the compartment (room) it is placed in, plus any hull skin within 8 m on non-design constructs.
* **Triggers:**
* Spider walking on the outside of that compartment's skin: after 3 s of movement, posts `HULL CONTACT: <ROOM NAME>` (amber) to the ship's alarm panel and Engineer's panel.
* Spider anchoring (clank), piercing, or punching: immediate `HULL BREACH ATTEMPT: <ROOM NAME>` (red) with an audio chime on the bridge.
* Throttled to at most one alarm per room every 10 s.


* **Cost:** event-driven. The Spider's anchor, pierce, punch and 1 Hz walk-tick hook checks `ShipRooms.HasContactSensor(body, comp)` (one bit per compartment, cached at build). Zero per-tick polling.

### Welded hole patches

Shared with bore holes (`ConstructBores`) and breaching holes (`ConstructBreach`):

* **Trigger:** a player (or Robot/Construction/Spider shell with a `Welder Arm`) holds the Welder tool on a holed construct part or a `Construct.SkinCuts` rim within reach.
* **Time and cost:** 4 s for a 0.3 m Spider hole (1 steel unit), 10 s for a 1.1 x 2.1 m breach hole (4 steel units).
* **Result (server authoritative):**
* Construct part: removes the targeted `HullHoles.Hole` from the part's key (`Holed (...)` -> original base part when the last hole is removed), queues rebuild in `HolesWaiting`, sets `c.Dirty`.
* Design skin: removes the entry from `Construct.SkinCuts` (and any linked extra compartment way), subtracts the exact stored hole area (`0.0707 m2` for a Spider hole) from `CfgKey.Hole` on the compartment shell part (clamped >= 0), and queues the element mesh rebuild.


* **Sync:** construct part swap rides `world.StructureDirty`; design skin cut removal sends `Msg.SkinCut` with `op = Remove`.

### Audio and visual tells

| Event | Hearing radius (air / through hull) | Visual tell |
| --- | --- | --- |
| Spider foot ticks (Battery) | 6 m / 4 m through hull | Faint leg shadows |
| Magnet anchor clank | 12 m / 10 m through hull | All 6 feet lock, knee lamps green |
| Laser pierce & ring | 10 m / 8 m through hull | Red glowing ring on the inside of the wall + sparks |
| Punch ram blow | 40 m / 30 m through hull | Metal dust puff, rattling bottle, clacking rear hatch |
| RC Engine running | 35 m / 20 m through hull | Exhaust smoke puffs from +z pipe, frame vibration |
| Stinger jab | 8 m | Blue-white copper arc at tip, sparks on shorted panel |

Audio runs through existing OpenAL 3D sources (`Source/Audio`), with a low-pass filter when the listener is on the opposite side of a hull wall (UNVERIFIED whether an occlusion filter already exists in `Source/Audio`; fallback is volume attenuation by 0.5x).

## 5.7 Host vs client, wire, saves and cost per tick

### Wire additions (one `ProtocolVersion` bump for this phase)

* `InputCmd`: optional `byte ShellButtons` (5 bits used).
* `Msg.SpiderEvent` (appended to `enum Msg : byte`): `u8 player, u8 kind (0=StingJab, 1=ShortPart, 2=SuitLeak, 3=Alarm), u16 body, u16 part, u8 extra`. Reliable ordered, 7 bytes.
* `Msg.SpiderHud` (sent only to the wearing client at 4 Hz while cutting/heating, or on state change): `u8 heat, u8 air, u16 doneMm, u8 stage, u16 fuelMilli`. 7 bytes, unreliable sequenced (authoritative HUD sync without bloating `WriteOwn`).
* `CActKind` / `Msg.SkinCut`: `op = Remove` added for welded patches.

### Host vs client behaviour

* **Host:** authoritative on stinger raycast, all target effects, `PartShort` timers, `SuitLeak` drain, contact sensor alarms, and patch completion.
* **Client:** predicts only movement and plays the stinger rear/jab animation immediately on `SpiderSting` press (corrected if server refuses). Renders the bottom-left HUD from local `MoveState` (grip, surface class, legs lost, version, power) plus `Msg.SpiderHud` (heat, air, cut progress, fuel).

### Save format

* **Keybinds:** appended to the existing `Keybinds` file (no new save file, so `SavePaths.SaveFiles` is unchanged).
* **World save (`WorldSaveBodies`):** active `PartShort` entries (<= 128 x 7 bytes) and per-player `SuitLeakTicks` (u16 per player) saved in the existing body/player sections. Old saves default to 0.

### Cost per tick

* Server: `StingerRun` ticks only active jabs (< 2 microseconds each); `PartShort` ticks at 10 Hz (< 5 microseconds for 128 slots); `SuitLeak` ticks at 1 Hz per leaking player (< 1 microsecond). Zero allocations.
* Client: `UiSpiderHud` draws ~18 ImGui primitives per frame when wearing a Spider (< 0.05 ms CPU, 0 bytes allocated).

## 5.8 Build order and hand tests

1. Add the 6 `Spider*` actions + `ShellLink` to `Keybinds` and `ShellButtons` to `InputCmd`.
2. Implement `UiSpiderHud.cs` (bottom-left panel, zero-allocation formatting, hooked into `Ui` and `SandboxLocalReset`).
3. Implement `GameShellStinger.cs` (`StingerRun` state machine, raycast, `PartShort` pool, `SuitLeak`, cable cut hook with fallback to `ConstructLinks`).
4. Add `Hull Contact Sensor` part and `DesignFittings` piece; wire alarm posts to the alarm panel.
5. Add welded hole patch path to the Welder tool (construct parts and `SkinCuts`).
6. Bump `ServerBrowser.ProtocolVersion` and add history comment.

**Hand tests (throwaway `--save-dir`):**

* Rebind `SpiderCut` and `SpiderView` in Settings, restart, confirm bindings persist.
* `--window-shot spider-hud.png --design "Zero Day 271126 cockpit window"`: link into a Spider (Laser + Battery, then Punch + RC Engine), verify bottom-left HUD shows all six fields cleanly in ASCII with no overlapping text, and toggle 1P/3P with `SpiderView`.
* Sting a door panel, a powered machine, a cable, and a suited test client (`--net host` + `--net join:IP`): verify door opens and ignores auto-close for 20 s, machine stops for 20 s, cable cuts, and suit air drains over 60 s.
* Fit a Hull Contact Sensor in a room, walk and anchor a Spider on its outer skin, verify `HULL CONTACT` and `HULL BREACH ATTEMPT` lines appear on the alarm panel.
* Weld a 0.3 m hole shut on a steel plate and on a design skin; confirm `CfgKey.Hole` returns to 0 via `--design-check --air`.

## 5.9 Risks and open questions

* **Risks:**
* `Brutal.ImGuiApi` text overloads may take `string` only; if so, use a pre-populated static string table for 0..100% and 0.0..9.9g to keep frame allocations at zero.
* Shorting an airlock door could trap or vent a room unexpectedly; ensure the inner/outer airlock interlock is bypassed only on the shorted leaf, not the whole ship.
* `LMB` conflict when a Spider swaps stingers for a Grip Arm or Welder Arm on the Gantry must be tested so the player can still both grip and cut.


* **Open questions (defaults taken):**
* Does a shorted door always open if closed and lock if open? **Default:** yes, for 20 s.
* How does a player patch a punctured space suit? **Default:** 3 s with a Welder or at a Med bay / Airlock suit locker; UNVERIFIED if a suit-repair item exists.
* Should the HUD show a live numeric countdown for the 20 s short on a target? **Default:** no; only the sparks and audio on the shorted part tell the player.
