# 2. Spider shell, part 1: frame, modules, power, rig, dock and chair link

Scope: how robot shells work in the code today, then the exact additions that make the Spider exist as a shell a player can build, wake in from a chair, walk on a floor, fold into its own pod and lose to one hit. Walking on walls, cutting, stinging, the HUD and the crawl-through are later sections. Everything under "today" was read in the code on 2026-11-30 (protocol 515); anything not opened is marked UNVERIFIED.

Units: metres, seconds, kilograms. The mover's gravity is `World.Gravity = 18` m/s2 (not 9.81). The simulation is 60 Hz, a server tick may spend at most 8 ms of CPU, and a steady tick allocates nothing.

## 2.1 How shells work today

### The data: `Constructs/Shells.json` (format `call-of-slop-shells/1`, 8.7 KB)

| Key | Meaning | Wire or save role |
| --- | --- | --- |
| `slots` | exactly `["head","back","leftArm","rightArm","leftLeg","rightLeg"]`; the parser refuses any other list | slot index = byte position in the kit; "a new slot goes at the end" |
| `modules[]` | `name`, `slot` (`head`, `back`, `arm`, `leg`), `kind`, optional `part`, `speed` and `damage` (0.5 to 1.5), `tool`, `view`, `rate`, `tier`, `takes`, `joints {hip,knee,hock,ankle}`, `hock [up,back]` | a module's list index is a wire and save byte (at most 254); new ones go at the end |
| `frames[]` | `name`, `part`, `scale` (0.1 to 3), `speed` (0.2 to 2), `damage` (0.1 to 5), `lift` (0.1 to 10), `jump` (0.1 to 2), `climb` (0.05 m to 5.1 m), `sit`, `jobs`, `slots{}`, `fixed[]`, `fold{}` | a frame's list index is its wire byte (at most 255); frame 0 must be the Robot Shell at 1/1/1 |

Frames today: 0 Standard (scale 1), 1 Mining (1.5), 2 Half (0.5), 3 Construction (2.8), 4 Service (0.1). Thirteen modules, indexes 0 to 12 (Optics Head ... Sprayer Arm). `fold` is strictly a biped pose: `hip`, `knee`, `bend`, `leftShoulder`, `rightShoulder`, `leftElbow`, `rightElbow` (degrees, within 180), `head`, `drop`, `shift` (person-metres, -0.5 to 1.5) and `height` (0.2 to 2). An unknown fold key throws.

### The code: `Source/Constructs/ShellFrames.cs` (530 lines)

- `enum ShellModuleKind : byte { Head, Pack, Hopper, Hand, Drill, Leg, Tool }`, parsed by name with `Enum.TryParse`; an unknown kind refuses the whole file.
- `ShellFrames.SlotCount = 6`; `SlotKind(i)` is `0 => head, 1 => back, 2 or 3 => arm, else leg`.
- `ShellFrames.Parse(string json)` throws `FormatException` with a reason; every frame must have a module in every slot.
- Kit: one byte per slot, 0 = the frame's own module, else 1 + module index. A standing shell keeps it in three hidden part settings, `CfgKey.ShellKit0..2`, two slots per setting (`ReadKit`/`WriteKit`), so it rides saves, blueprints and the construct sync (CBody) with no code of its own. Worn, it is `Player.ShellMods` (`byte[SlotCount]`).
- `Fit(ShellFrame into, byte frame, ReadOnlySpan<byte> kit)` fills the player's own `Player.ShellKit` object without allocating: pace and damage are the frame's times each module's.
- `FitRefusal(frame, slot, module)` is the gantry's rule: fixed slots, wrong slot kind, modules with no `part`, hoppers and drills are refused.

### The parts: `Source/PartKit/Generators/ShellParts.cs` (839 lines, generator name `shell_parts`, output `Constructs/Parts/Shells`)

- A shell body is a one-part construct with `"shell": {"body": true}`, a `channel` setting (1 to 99) and a `bottom` socket. `ServiceShell()` shows how a tiny one is made: draw `Robot(full, 1, ...)` at a person's size, multiply every box by the scale, and grow any axis under 16 mm to 16 mm (a part box under 1 cm is refused).
- `Chair()`: "Shell Control Chair", `role: "seat"`, `"shell": {"range": 3000}` (metres). `ConstructShell.Parse` refuses a `range` on anything that is not a seat, and caps it at 20,000 m.
- `Module(name, desc, mass, look)` makes each module a small part with a `bottom` socket, `Stats(mass, 60, 2, 2)`.
- Pods: `PodSizes = [("Tiny","tiny",0.35,0.55,0), ("Small","small",0.62,1.0,0), ("Medium","medium",0.95,1.5,5400)]` (half width, depth, bin units), each bolted-on and flush. Micro is the Tiny drawing at `MicroScale = 0.3` through the part key `shellPod.scale`.
- Recipes live in `Source/PartKit/Generators/Assembling.cs` as `Rec(output, seconds, tier, m: [...], p: [...])`, which writes `Constructs/Assembling.json`.

### Pods and docks: `Source/Constructs/ConstructShellPod.cs` (681 lines), `Source/Game/GameShellPod.cs` (313 lines)

- Part key `"shellPod": {"class","half","top","depth","flush","scale"}`.
- `ClassNames = [Micro, Tiny, Small, Medium, Large, Huge]`, `ClassHeights = [0.3, 1, 2, 5, 15, 30]` m. `ClassOf(frame)` compares `World.PlayerHeight (1.8) * scale` with those; `Fits(pd, frame) => ClassOf(frame) <= pd.Class`. Nothing checks the pod's real depth.
- A docked shell is not a part. It is the pod's hidden settings: `PodShell` (frame + 1), `PodChannel`, `PodOwner`, `PodOre`, `PodOreUnits`, `PodTag`, plus the wear, health and kit keys. So it cannot be hit or taken, and it saves with the pod.
- Docking: the wearer stands in the frame that rises from the pod and presses F. `ShellPodUse` checks (welded, not wrecked, empty, not busy, `FitRefusal`, `InFrame`), calls `ShellReturn(..., pod:)`, then starts a `PodJob` (phase `Dock`, 3.5 s: fold by 1.8 s, then drawn in). Waking is phase `Wake`, 3.5 s (rise 1.5 s, then unfold), after which `PodWoken` calls `TakeOut` and `ShellEnter`. At most `MaxJobs = 32` jobs; the tick walks only the jobs.
- Wire: `Msg.ShellPod` = u16 body, u16 part, u8 on, then (on) u8 phase, u8 frame, u8 player, vec3 from, f32 yaw, f32 seconds already run. Reliable ordered; joiners get every running job.
- Twice a second a powered pod charges the docked shell's power cell (`PodChargeStep = 2` of 255 wear per step, about a minute from flat).
- The other dock is the wall "Robot Shell Dock" (`ToolDockFits == "Robot Shell"`): it holds only the Robot Shell, as a real part clamped on a socket.

### Linking: `Source/Game/GameRobotShell.cs` (725 lines), `Source/Constructs/ConstructShell.cs` (144 lines)

State machine (server; `ShellRun[256]` by player id, no allocation):

1. **Seated.** `SandboxShellChair(p, ref hand, chair, seat, now)` runs from the seated loop. First tick: `SatAt = now`, notice "Linking to a robot shell...".
2. **Link-up, 2.0 s** (`ShellLinkSeconds`). After it, every 10th tick (`ShellCheckEvery`), `ConstructShell.Find(world, chair, seat, player, out part, out why)` picks the nearest candidate on the chair's channel within range that is the player's, nobody's or their faction's: a shell standing alone, a pod that `Holds`, or a shell clamped on a Robot Shell Dock. Refusals are said at most every 4 s.
3. **Pod wake** (if the hit is a pod): `PodWakeAsk` starts the 3.5 s job. **Dock**: the shell part is cut out of the ship (`Constructs.CutOut`).
4. **Enter.** `ShellEnter`: the body's position, yaw, pitch, health, hands and backpack are stored in `ShellRun`; the player takes the shell's wear, frame, kit and health; **the shell's construct is removed** and the player is teleported to its feet. `p.InShell = true`, `p.Sim.Frame = frame`.
5. **Worn.** `ShellTick` (every 10 ticks per wearer): the chair must exist, the seat must still be theirs and unbroken, and the shell within `ShellRange` of the chair, or the link drops.
6. **Return.** `ShellReturn(p, lost, why, dock?, pod?)`: held things and the shell's pack are dropped; the shell stands again as a new one-part construct with its channel, wear, kit and health (or goes into the pod's settings, or is lost); the body gets everything back. `Spent = true`: they must stand up before the chair links again. Ways out: Esc menu (`CActKind.ShellLeave`), F on a free dock or in a pod frame, link lost, leaving the game, or death.

Wire: `Msg.Shell` = u8 player, u8 on, u16 chair body, u16 seat part, 8 x u8 wear, u8 frame, u8 hopper material, u16 hopper units, then one byte per slot (the reader tolerates fewer with `r.Has(1)`). Reliable ordered, re-sent to joiners. `MoveState.Frame` is never in a snapshot; clients learn it from `Msg.Shell`.

### What the player becomes

A worn shell is the player. The mover runs inside `World.Body(in MoveState s)`, a scope that sets `World.BodyScale` to the frame's scale, so the capsule is `PlayerRadius 0.4 * scale` by `PlayerHeight 1.8 * scale` and the eye `EyeHeight 1.6 * scale`. Step height (0.55 m) stays a person's; jump and climb come from the frame. Pace is `ShellMoveMult = wear share * frame.Speed` times `World.WalkSpeed = 6` m/s. Every tool, seat and prediction path is the player's own. On the host and on a joined client the code is the same; the client predicts with the frame it heard.

### Damage and death

`ShellHit(victim, amount, part)` multiplies a hit by the fitted `Damage`, then by where it landed: an arm or leg hit wears that actuator (`ShellWork.LegL/LegR/ArmL/ArmR`) and only 25 % reaches health; the body wears plating and the power cell; the head may hit processor or optics. There are eight wear bytes (`ShellWear.Works = 8`), 0 new to 255 failed. A killing hit calls `ShellTakesDeath`: `ShellReturn(lost: true)`, the shell is gone for good and the player wakes in the chair unhurt. Shell health is kept on the part and does not heal (`World.MaxHealth = 120`).

### Gantry and rendering

The Shell Gantry (`ConstructGantry.cs`, `GameShellGantry.cs`) swaps a module on a shell standing in its bay from its parts table: `CActKind.Gantry` (u16 body, u16 part, u8 slot, u8 module), five arms, `ArmOf(slot)` maps slots to arms, `SlotLocal(def, slot)` gives each slot's point. Worn and standing shells are drawn as the **player's biped rig** (`Scene/Rigs/PlayerRig.cs`, `ShellModuleNodes.cs`, `ShellKitNodes.cs`); `Render/LegAnimator.cs` (800+ lines) animates exactly two feet. `ShellPodRender.cs` draws the fold from `ShellFold`.

## 2.2 The additions

### A. Frame 5 and its modules in `Shells.json`

Proposed entries, all appended. Module indexes continue from 12.

```
modules:
13 { "name":"Spider Leg Bank", "slot":"leg", "kind":"legBank", "part":"Shell Spider Leg Bank", "legs":3, "grip":"magnet",
     "reach":0.30, "joints":{"hip":0.55,"knee":0.9,"ankle":0.05} }
14 { "name":"Stinger Limb",    "slot":"arm", "kind":"stinger", "part":"Shell Stinger Limb", "reach":0.35, "stroke":0.6 }
15 { "name":"Cutter Laser",    "slot":"back","kind":"laser",   "part":"Shell Cutter Laser", "cuts":3, "heatAir":90, "heatVacuum":50 }
16 { "name":"Punch Ram",       "slot":"back","kind":"punch",   "part":"Shell Punch Ram", "holes":24, "blows":2 }
17 { "name":"Spider Battery",  "slot":"core","kind":"battery", "part":"Shell Spider Battery", "runMinutes":40, "speed":0.9 }
18 { "name":"Spider RC Engine","slot":"core","kind":"engine",  "part":"Shell Spider RC Engine", "fuel":"fuel", "tank":0.25,
     "idleRpm":6000, "workRpm":15000, "maxRpm":22000, "noise":3 }
frames:
5 { "name":"Spider", "part":"Spider Shell", "scale":0.2, "speed":0.25, "damage":2, "lift":0.1, "sit":false,
    "jump":0.3, "climb":0.15, "jobs":["saboteur"], "rig":"spider", "surface":"any",
    "slots":{"head":"Optics Head","back":"Cutter Laser","leftArm":"Stinger Limb","rightArm":"Stinger Limb",
             "leftLeg":"Spider Leg Bank","rightLeg":"Spider Leg Bank","core":"Spider Battery"},
    "fixed":["leftLeg","rightLeg"],
    "fold":{"tuck":0.85,"kneeUp":70,"stingerFlat":1,"drop":0.6,"height":0.5} }
```

Points an outside reviewer should check:

- **`speed`.** The concept says 0.9, but pace is `frame.Speed * 6 m/s`, which would be 5.4 m/s for a cat-sized drone. The concept's own walk darts at about 1.5 m/s, which is `speed` 0.25 (the parser's floor is 0.2). Default taken: 0.25, with wall and ceiling pace as a 0.78 multiplier in the surface code (0.7 / 0.9). UNVERIFIED: whether any other factor shrinks small shells' pace (the Service Shell at 0.6 would be 3.6 m/s).
- **`surface: "any"`** replaces the concept's second `climb` key. It is parsed here and read by the movement section.
- **`rig: "spider"`** is a new frame key (default `"biped"`) that selects the six-leg rig and the spider fold keys.
- **New kinds** `LegBank`, `Stinger`, `Laser`, `Punch`, `Battery`, `Engine` go at the end of `ShellModuleKind`. `Parse` needs each one's fields and ranges; none has a `tool`, so the wearer keeps `Hands` and the new actions are keybinds (later section).
- **Swappable on the gantry:** back (Laser or Punch), core (Battery or RC Engine), head (Plated Head), arms (Grip Arm or Welder Arm, as the concept says). `FitRefusal` gains one rule: Spider modules fit only a frame whose `rig` is `spider`, and biped legs never fit it.

### B. The power slot (the main structural choice)

Karl's decision is that both versions (Laser, Punch) and both power options (Battery, RC Engine) ship, and the mock-up switches them independently. Six slots cannot hold both a tool and a power source for a body whose back is the tool.

| Option | What changes | Cost |
| --- | --- | --- |
| **A (default): a seventh slot `core`** | `SlotCount` 6 to 7; `Slots`, `SlotKind` (`6 => "core"`), `SlotLabel`; `KitKeys` gains `CfgKey.ShellKit3` (appended to `CfgKey`); biped frames may leave `core` empty (relax the "no module in its slot" throw for this slot only); `ConstructGantry.SlotLocal` gets a case (its `ArmOf` default already sends slot 6 to a lower arm) | `Msg.Shell` grows by one byte; `DockedShell.Kit` is a `ulong`, so 8 slots fit; every `new byte[SlotCount]` and `stackalloc` follows the constant. UNVERIFIED: every reader of `SlotCount` in the gantry UI and `ShellModuleNodes.cs` |
| B: four back modules (Laser+Battery, Laser+Engine, Punch+Battery, Punch+Engine) | data only | four parts and recipes for two ideas; a swap of power re-makes the tool |
| C: two frames (Spider, Spider RC) | data plus a second body part | power cannot be changed after building |

Power rules (server, in a new `Game/GameShellSpider.cs` partial, ticked every 10 ticks with `ShellTick`, per wearer, O(1), no allocation):

- **Battery.** Charge is the existing power-cell wear byte (`ShellWork.Power`: 0 full, 255 flat), so it already saves, shows to peers and recharges in a powered pod. Drain: walking and idling take 255 over `runMinutes` (40 min); cutting or punching drains at 8 times that. At 255 the drone stops (pace 0, no actions) until carried or the link is left. Silent. `speed` 0.9 on the module is the "heavy for its size" cost.
- **RC Engine.** Runs on `tank` 0.25 units of the game's fuel material, held in one new hidden setting on the shell part (`CfgKey.ShellFuel`, 0 to 250 thousandths) and in a new `DockedShell.Fuel`. The pod refills it from the ship's fuel only if it has a fuel port (default: no; the tank is refilled by hand with a fuel can, as an open question). Burn gives about 3 hours at idle. The power cell does not drain. It is loud: its `noise` feeds the same hearing number the foot ticks use (counterplay section), and it smokes from the +z pipe.
- **The Tiny Engine Kit size question.** The Engine Kit's size table (`Constructs/ModularEngine.json`, written by `--gen-parts engine_parts`) has four knots: small (scale 1, 40 kW, 900 to 7,000 rpm), medium (4, 800 kW), large (16), capital (64); `EngineKit.SizeWords = ["Small","Medium","Large","Capital"]`. Pieces between knots read kW and rpm in log-log. Extrapolating below Small with the small-to-medium slope (2.16) gives about 0.28 kW at scale 0.1, a believable RC engine. But the kit builds engines as constructs of pressed parts on a 5 cm lattice, and a shell module is one part. **Default taken: the RC Engine is a single module part drawn by `ShellParts.cs` in the engine pieces' look, with its numbers in `Shells.json`, and no Tiny size is added to the kit in this phase.** A real Tiny knot (scale 0.1, 0.3 kW, idle 6,000, peak 15,000, max 22,000 rpm) is listed as optional follow-up work, because it touches every reader of the sizes table and the press lattice. This departs from the concept note that "a Tiny size has to be added"; Karl should confirm.

### C. Parts in `ShellParts.cs`

- `SpiderShell()`: "Spider Shell", drawn at full size as a hexagonal puck and scaled by 0.2 with the 16 mm rule, as `ServiceShell()` does. Real size: puck 0.1 m deep, body 0.25 m tall, leg span 0.6 m. `Stats(3, 20, 1, 1)` (3 kg; tune). Its collision solid is one hidden box about 0.3 x 0.12 x 0.3 m so a standing spider can be stamped on or shot. `"shell": {"body": true}`, channel setting, `bottom` socket.
- Module parts through `Module(...)`: "Shell Spider Leg Bank", "Shell Stinger Limb", "Shell Cutter Laser", "Shell Punch Ram", "Shell Spider Battery", "Shell Spider RC Engine". Safety orange only on stingers and knees; boxes that meet overlap by 3 mm, never coplanar.
- Added to `Make()` beside the other shells and to `Modules()`.

### D. The six-leg rig and the fold pose

- New `Source/Scene/Rigs/SpiderRig.cs` and `Source/Render/SpiderLegs.cs`; nothing is added to `LegAnimator` (it is biped throughout). The draw paths that pick the player's rig for a worn or standing shell (`ScenePresentation.DrawShellStand`, UNVERIFIED beyond its name) branch on `frame.Rig`.
- State per player: a fixed array of 256 structs, each with six feet (planted point in the ridden body's frame or the world, phase, lift). No allocation after start-up.
- Gait: alternating tripod, sets {L1, R2, L3} and {R1, L2, R3}. A foot stays planted until it falls more than 0.6 of its reach (0.30 m) behind its rest point, then swings to the rest point led by velocity * swing time. So stride matches speed with no cadence table. Two-bone IK per leg (thigh 0.17 m, shin 0.20 m real), hip swivel about the body's up. Stingers stay folded under the head in this phase.
- The rig is cosmetic and client-side: it is derived from position, velocity and the up vector every peer already has. Nothing about feet goes on the wire, and a rig bug cannot desync.
- Leg loss without a wire change: each bank's existing wear byte (`LegL`, `LegR`) maps to legs lost at 85, 170 and 255. The movement section applies -15 % grip and -10 % pace per leg; the rig hides those legs.
- Fold: `ShellFold` gains `Tuck` (0 to 1, how far feet pull in to the puck), `KneeUp` (degrees) and `StingerFlat` (0 to 1), accepted only when `rig` is `spider`; `drop` and `height` keep their meaning in person-metres (height 0.5 is 0.10 m real). `ConstructShellPod.Pose` already gives `fold` 0 to 1 over the job; `ShellPodRender` passes it to the spider rig.

### E. The Spider's own pod

By class the Spider (1.8 * 0.2 = 0.36 m) is already Tiny and would dock in today's Tiny pod. That pod is 0.7 m wide (0.82 m with its flange) and 0.55 m deep, far too big for a 0.5 m cabinet column or a folded drone of 0.3 x 0.3 x 0.1 m. Addition:

- A fourth pair made as Micro is: "Spider Shell Pod" and "Spider Flush Shell Pod" = the Tiny drawing at scale 0.6, `{"class":"tiny","half":0.21,"top":0.33 (flush 0.018),"depth":0.33,"flush":..,"scale":0.6}`, power 10 W, mass 10 kg. The description and `Stats` switches in `Pod()` key on `z.Class` today and must key on the name.
- `Fits` gains a depth test so a Half Shell is not folded into it: `ClassOf(frame) <= pd.Class && frame.Fold.Height * frame.Scale <= pd.Depth + 0.001`. Checked against every shipped pairing: Service in Micro 0.095 <= 0.165, Half in Tiny 0.475 <= 0.55, Robot in Small 0.95 <= 1.0, Mining in Medium 1.5 <= 1.5, Spider in Spider pod 0.10 <= 0.33, Half in Spider pod 0.475 > 0.33 (refused, as wanted).
- `DockedShell` and `Store`/`Read`/`Stand` carry the seventh kit byte and the fuel; the pod part gets the `ShellKit3` and `ShellFuel` settings through the same `AddSettings` path.
- A pod on a wall or ceiling works today for bipeds; for the Spider the stand point (`StandFeet`) should put it on the pod's own face. Until wall walking exists (next section) the hand test uses a floor pod.

### F. Link flow, including small shuttles

The chair flow is unchanged: sit, 2 s, `Find`, pod wake 3.5 s, `ShellEnter`. Two additions:

1. **Choosing which shell.** `Find` takes the nearest shell on the channel, so a ship with Service Shells and a Spider on one channel gives whichever is closer. Default: no code; players give the Spider its own channel. Open question: a frame filter setting on the chair.
2. **Small shuttles with no room for a chair.** The link assumes a seat end to end: `shell.range` is refused on non-seats, and `ShellTick` drops the link when `chair.SeatOf(player) < 0`. So the cheapest route is a seat, not a panel. Default taken: a new optional key `"shell": {"range": 300, "link": "ask"}` on small cockpit seats. With `link: "ask"` the 2 s timer does not start on sitting (a pilot must not fall into a drone); it starts on a new act `CActKind.ShellLink` (appended), bound to a rebindable key, and is refused while the ship is under thrust by that sitter. Everything after is the same code. The cabinets concept leaned towards the Engineer's Panel instead; that needs a standing-body path through `ShellRun` (body position, the `SeatOf` checks, drawing the body) and is listed as the alternative.

Host and client: all of this is server code; the joined client sees notices, the helmet view (`ShellLinkView`) and `Msg.Shell`.

### G. Recipes (existing table, `Assembling.cs`)

| Output | Materials | Parts | Seconds | Tier |
| --- | --- | --- | --- | --- |
| Spider Shell | steel 6, copper 3, rubber 1 | Circuit Board 1 | 18 | 2 |
| Shell Cutter Laser | steel 3, copper 5, gold 1, glass 1 | Circuit Board 1 | 20 | 2 |
| Shell Punch Ram | steel 5, rubber 2 | Bearing 1 | 14 | 2 |
| Shell Stinger Limb | steel 1, copper 1 | Bearing 1 | 6 | 2 |
| Shell Spider Leg Bank | steel 2, copper 1, rubber 1 | Bearing 3 | 8 | 2 |
| Shell Spider Battery | steel 1, copper 4 | none | 10 | 2 |
| Shell Spider RC Engine | steel 3, copper 1, rubber 1 | Bearing 1 | 16 | 2 |
| Spider Shell Pod / Flush | steel 5, copper 1 / steel 4, copper 1 | Circuit Board 1 | 8 | 1 |

The first, second, fourth and fifth rows are the concept's; the rest are proposed. All materials (steel, copper, rubber, gold, glass) exist in `Constructs/Recycling.json`. No new table, station or material. The parts also need rows in `Constructs/Categories.json` so they appear in the Tab inventory.

## 2.3 Wire, save and budget summary

- **Protocol:** one bump (515 to 516, or whatever main is at merge), with a history comment: frame 5, modules 13 to 18, slot 7, `Msg.Shell` one byte longer, `Msg.ShellPod` unchanged, `CActKind.ShellLink` appended. Old peers are refused at join, as with every bump.
- **Save:** no new save file. New hidden settings `ShellKit3` and `ShellFuel` ride part settings. A shell saved before has neither and reads 0 (frame's own core module, empty tank; default: a new RC Engine is made with a full tank).
- **Off-screen:** a standing or docked Spider is already pure data (one part, or a pod's settings). Nothing ticks for it except the pod's twice-a-second charge.
- **CPU:** per wearer, one power step every 10 ticks. The rig is render-side: six two-bone IK solves per visible spider per frame, capped by `ShellRigMax = 32` standing rigs.

## 2.4 Build order

1. `ShellModuleKind`, slot 7, parser fields, `rig`/`surface` keys, fold keys; `Shells.json` entries. Build; the game refuses a bad file with a reason at start.
2. `ShellParts.cs`: body, six modules, the Spider pod pair; `Assembling.cs` rows; `Categories.json`. `--gen-parts shell_parts --check`, then `--check-construct-parts`.
3. `Fits` depth rule; `DockedShell`/`Store`/`Read` for the new settings.
4. `SpiderRig` and the fold; branch the shell draw paths on `rig`.
5. Power step (battery drain, fuel burn), pod refuel decision.
6. `link: "ask"` seats and `CActKind.ShellLink`.
7. Protocol bump, gantry `SlotLocal` case and panel row for `core`.

Hand tests (throwaway `--save-dir`, never real saves): `--preview-shot "Spider Shell" --views iso,top`; a `--window-shot` with `--do` that sits in a chair, links, walks and docks in a Spider pod, once as host and once with `--net join`; the gantry swapping Laser for Punch and Battery for RC Engine; one killing hit, confirming the wake in the chair and that no shell stands; a save and reload with a Spider docked and one standing.

## 2.5 Risks

- **Biped assumptions outside the rig.** First-person arms, hit zones (`BloodPart` legs and arms), the prone filter (`ShellCrawlFilter`) and the seated-body drawing all assume a person's shape. Each needs a `rig` check; the list is UNVERIFIED until grepped.
- **Capsule against shape.** The mover's capsule is 0.16 m across and 0.36 m tall, while the drone is 0.6 m across and 0.25 m tall. It will pass gaps its legs would not and be missed by shots at its legs. Accepted for this phase; a wider, lower hit box for shells with `rig: spider` is the fix.
- **Step height.** The 0.55 m person's step stays, so a 0.36 m drone "steps" onto half-metre ledges. The Service Shell has the same flaw today. A per-frame step (default 0.1 m for the Spider) is a small change in the mover and should be decided with the movement section.
- **Slot 7** touches gantry code this section did not fully read. If the audit finds more than about a day's work, fall back to option B.

## 2.6 Open questions, with the default taken

| Question | Default |
| --- | --- |
| Power as a seventh slot, four back modules, or two frames | seventh slot `core` |
| Tiny Engine Kit size now | no: one module part with its own numbers; kit knot later |
| `speed` 0.9 (5.4 m/s) or 0.25 (1.5 m/s) | 0.25 |
| The Spider's pod: today's Tiny pod, or its own smaller one | its own, Tiny class at scale 0.6, plus the depth rule in `Fits` |
| Shuttle link: cockpit seat with `link: "ask"`, or the Engineer's Panel | cockpit seat |
| RC Engine refuel: by hand, or from a pod with a fuel port | by hand |
| Per-leg loss on the wire | no: derived from the two bank wear bytes |
| Chair picks nearest shell of any frame | unchanged; use channels |
