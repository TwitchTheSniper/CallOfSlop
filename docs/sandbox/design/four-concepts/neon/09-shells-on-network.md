# 9. Service Shells on the network: walking, autonomous jobs and the services map

This section specifies how `Service Shell` units (frame 4, scale 0.1, 0.18 m tall) operate inside the service network built in sections 06–08. It covers first-person driving inside ducts, flap-valve airlock cycling, entering machine and cabinet service levels, zero-g magnetic feet, autonomous jobs gated strictly on free NPC crew, the "dots on edges" off-screen simulation, and the Engineer's panel services map.

Everything marked **checked** was read in `code/Shells.json`, `code/ShellFrames.cs`, `specs/network.md`, `specs/cabinets.md` and `concepts/shell-routes.html`. Anything not opened is marked UNVERIFIED.

## 9.1 Decisions already made (fixed)

* **No person ever crawls the network.** Only robot shells (`Service Shell`, `Spider Shell`, and `Half Shell` in crawlways) enter it.
* **Autonomous work requires a free NPC crew member.** An NPC who is not at a station, not asleep and not busy links in to run autonomous jobs. With no NPC free, shells stay docked in their nooks until a player links in and drives one directly.
* **Zero-g:** shells walk duct floors on magnetic feet; the overhead rail stays for parts totes.
* **Scale to data points:** a shell inside a duct is a dot on an edge (zero per-tick physics cost). It materialises into a body only when entering a room or service level, when a player links to it, or when a player is near a grille or skirting flap.

## 9.2 Driving a linked Service Shell in the network

### Linking in (ships and shuttles)

* **Large ships (with a Shell Control Chair):** sit in the chair on the Service Shell's channel -> 2 s link-up -> nearest docked Service Shell wakes from its Micro pod in the nook (`GameRobotShell.cs`).
* **Shuttles / small ships without a chair (lean from `specs/cabinets.md`):** a player standing at the **Engineer's panel** (or clicking a shell on the services map) can press `Link` (`CActKind.ShellLinkPanel`, appended). Their standing body remains at the panel (held in `ShellRun` with `PanelBody/PanelPart` instead of a seat; any damage to the player's body or moving > 2 m drops the link). This complements section 02's cockpit-seat `link: "ask"` for the Spider.

### Movement inside ducts, risers and crawlways

* **Speeds:** `2.0 m/s` walking in ducts and crawlways; `3.0 m/s` when clipped onto a keel rail tote; climbs `0.25 m` riser rungs automatically (`Climb = 0.30 m` in `Shells.json`).
* **First-person view:** camera at `0.15 m` above the grating/duct floor, headlamp (`SpotLight`, 2.2 m range) sweeping ahead. The player sees stencilled frame numbers (`FR 24`), gold `NOOK >` / `< RISER` arrows, orange power and violet data cables on wall clips in plain sight, overhead logistics tube carriers zipping past, and bright slotted corridor grilles looking down into rooms.
* **Zero-g magnetic feet:** when a ship has no deck gravity (`!s.RideFeltOn` or `|RideFelt| < 0.2 g`), a Service Shell inside a network edge stays clamped to the duct floor (or riser rung face) using the same `ConstructRide` floor-lock rule as magnet boots, without needing the Spider's full arbitrary-ceiling cling.
* **Way-marks (HUD assist):** when linked into a Service Shell, the HUD shows subtle ASCII directional markers toward the nearest active fault (red `CUT FR 24`), lowest-Tune hatch (amber), or nearest free nook (gold `NOOK 14m`).

### Flap-valve lock state machine (`Game/GameNetworkFlap.cs`)

Where a duct crosses a compartment boundary (`NetNodeKind.FlapValve`), two top-hinged flaps sit **0.60 m apart** with green (shut) / red (open) lamps on both sides:

| State | Condition | Duration | Behaviour |
| --- | --- | --- | --- |
| `Closed` | No shell within 0.30 m | - | Both flaps shut, both lamps green. Zero air flow. |
| `FreeSwing` | ` | P(CompA) - P(CompB) | <= 0.05 atm` |
| `LockCycle` | ` | P(CompA) - P(CompB) | > 0.05 atm` |

For autonomous shells moving as dots on edges, crossing a `FlapValve` across a pressure difference simply adds **3.0 s** to that edge's traversal time.

### Entering machine and cabinet service levels

Pressing `F` at a yellow rear hatch (or machine service hatch) enters its service level, using the existing service-hatch mechanic (`docs/sandbox/design/service-hatches.md`, UNVERIFIED exact class names). The front hatch lamp turns **amber** while the shell is inside and **green** when it leaves with Tune restored to 100%.

Service levels in `Constructs/Service.json` (first release ships the Life Support Unit and `SCR` Scrubber Stack immediately; the other 7 cabinet levels use the same data schema and are enabled in the same table):

| Cabinet / machine | Service level slots | Boost at 100% Tune (fades with grime; never worse than normal) | Grime source |
| --- | --- | --- | --- |
| Life Support Unit | Existing LSU level | Existing LSU boost | Hours running |
| `SCR` CO2 scrubber | Reuses `Scrubber Stack` (2 Filter Cassettes) | Air used per person x0.8 | People breathing (40 h) |
| `BAT` Battery drawer | 4 cell straps + balance lead (busbar ledge) | Capacity x1.1, charge rate x1.25 | Charge cycles |
| `FUL` Fuel cabinet | Fuel filter, vent flame trap | Fuel burn x0.95 | Fuel burnt |
| `H2F` Water reclaimer | Filter, UV lamp | Water recovery x1.2 | Litres treated |
| `O2` Oxygen bottles | Regulator seat | Refill rate x1.25 | Bottles drawn |
| `COL` Coolant pump | Impeller, shaft seal | Heat carried x1.2 | Hours under load |
| `FAN` Air handler | Dust filter | Fan power x0.8 | Hours running |
| `AVX` / `COM` | Card contacts, cooling fan | Sensor & comms range x1.1 | Hours powered |

## 9.3 Autonomous jobs and NPC gating (`Source/Game/GameNetworkShells.cs`)

### Free-NPC gate (hard rule)

Once per second (every 60 ticks, staggered by ship body id), the server checks `ShipCrew.HasFreeOperator(Construct ship)` (UNVERIFIED exact method in `Source/Game/GameCrew*`):

* An NPC counts as **free** if alive, aboard the ship, not seated at a combat/helm station, not asleep, not fighting boarders, and not hauling/repairing by hand.
* **If `false` (no free NPC):** no new autonomous jobs are dispatched. Any shell currently mid-job finishes its current edge or returns to its nearest free nook pod and docks.
* **If `true`:** the free NPC virtually "links in" (flagged busy on `ServiceOps` only while dispatching/monitoring, or shared across up to 2 shells per free Engineer/crew member) and dispatches idle docked Service Shells.

### Job priority queue

| Priority | Job kind | Trigger | Behaviour |
| --- | --- | --- | --- |
| 1 | `Charge` | Shell power cell wear > 178 (< 30% charge) | Route to nearest free Micro pod in a nook and dock until full. Services map shows dot greyed. |
| 2 | `Fault` | Any edge in `ShipNetworkState.EdgeCut != 0` or `ColumnUnplugged != 0` | Pick nearest free shell; take 1 cable unit from nook spares bin (if available); route over uncut walkable edges to cut endpoint; spend **6.0 s** splicing (8.0 s on logistics keel cuts); clear cut bit and broadcast `Msg.NetworkCut`. |
| 3 | `Spare` | A player drops a spare part in a `Spares hutch` or nook bin | Route to hutch/bin, pick up 1 spare (lift 0.1: one spare at a time), route to the machine/cabinet hatch that needs that part most, fit it (4.0 s), return to nook. |
| 4 | `Rounds` | Rounds enabled on Engineer's panel, and any reachable hatch has `Tune < 70%` | Pick lowest-Tune hatch, route there, spend 5.0 s servicing (restores Tune to 100%, hatch lamp amber -> green), continue to next low hatch or return to nook. |
| 5 | `Shelter` | Shell's compartment is vented | Shells do not breathe and keep working; they cross bulkheads only through `FlapValve` 3 s locks. |

## 9.4 "Dots on edges" simulation and materialisation

To keep server tick cost near zero even with dozens of ships, an autonomous Service Shell inside the network is **never** a physics mover or construct body unless a player can interact with it.

### Data structure (pre-allocated pool on `Construct`)

```csharp
public enum NetShellTask : byte { Docked = 0, ToFault = 1, Splicing = 2, ToSpare = 3, ToHatch = 4, Servicing = 5, Returning = 6, Charging = 7 }

public struct NetShellDot // 32 bytes; fixed array NetShellDot[8] per designed ship (max 8 autonomous shells)
{
    public byte Id;           // 0..7
    public byte NookNode;     // home nook node id
    public byte EdgeId;       // current edge (0xFF when docked or in room)
    public byte NextNode;     // direction along EdgeId
    public float EdgeT;       // 0..1 progress along EdgeId
    public float Speed;       // m/s (2.0 walk, 3.0 on rail)
    public NetShellTask Task;
    public byte TargetNode;   // destination node or cut edge id
    public float WorkLeft;    // seconds remaining in splice/service/lock
    public byte ChargeWear;   // 0 full .. 255 flat
    public byte CarryItem;    // 0 none, else spare item id
    public byte Flags;        // bit 0: materialised as body, bit 1: in flap lock, bit 2: player linked
}

```

### Materialisation rules (hysteresis prevents thrashing)

* **Dots-only mode (default):** `NetShellDot` advances at **1 Hz** (staggered by body id, ~1 microsecond per ship). For ships with no player within 400 m, `NetShellDot` does not even tick—its state is fast-forwarded on demand when a player approaches or opens the ship card.
* **Visible-in-duct mode (client visual only):** when any player is within **8 m** of a corridor soffit grille, skirting flap, or open duct hatch on that ship, the server sends the active `NetShellDot` records (at 1 Hz / on edge change). The client interpolates `EdgeT += Speed * dt / Length` and draws the 0.18 m Service Shell mesh + sweeping headlamp spot light + faint footsteps audio directly on the edge. Still **zero server physics**.
* **Materialised body mode:** only when a shell exits a skirting flap into a room (where a player can step over it or pick it up), enters a playable service level, or a player links into it. Then it spawns/binds as a real standing/worn shell via the existing `ShellEnter` / stand-in path, and collapses back into a `NetShellDot` the instant it re-enters a skirting flap.

## 9.5 Engineer's panel: the Services Map (`Source/UI/UiServicesMap.cs`)

Accessible from the Engineer's seat/panel (and read-only on the Command view's ship card):

* **Display:** 2D side/plan schematic rendered from `ShipDesign.Network` using ImGui draw lists (zero per-frame allocations):
* Gold lines for intact ducts/crawlways/risers; **pulsing red** for any edge with `EdgeCut != 0`.
* Moving gold dots for active `NetShellDot`s (greyed while charging); teal/orange dots when section 10 Logistics is active.
* Coloured squares at every `Hatch` and cabinet run showing Tune % (green >= 70%, amber 30-69%, red < 30% or `NO DATA`).


* **Controls (ASCII):**
* Toggle `AUTO ROUNDS [ON/OFF]` (sends `CActKind.NetworkRounds`).
* Status line: `OPERATOR: <NPC NAME>` or `NO FREE CREW - SHELLS DOCKED`.
* Click any docked/active Service Shell -> `LINK` button (triggers `CActKind.ShellLinkPanel` on shuttles/Engineer's panel).


* **Close rule:** because it takes the mouse, `UiServicesMap` joins `SandboxLocalReset` and the `Esc` close chain in the same commit.

## 9.6 Host vs client, wire, saves and cost per tick

### Wire format (`ProtocolVersion` bump)

* `Msg.NetShells` (appended to `enum Msg : byte`): sent to clients within 400 m on edge transition, task change, or join. Payload: `u16 body, u8 count`, then per active dot: `u8 id, u8 edgeId, u8 nextNode, u8 edgeTByte (0..255), u8 task, u8 targetNode, u8 chargeWear, u8 flags` (8 bytes per dot; max 67 bytes per ship).
* `CActKind.NetworkRounds` and `CActKind.ShellLinkPanel` appended to `CActKind`.
* **Host vs client:** host runs the NPC gate, Dijkstra pathing, splicing, Tune updates and flap-lock timing. Clients smoothly extrapolate `EdgeT` between messages for grille/map rendering and play flap/lamp animations.

### Saves

`NetShellDot[8]` (256 bytes per ship) and `AutoRounds` (1 bit) are saved in the construct body's record in `WorldSaveBodies`. No new save file.

### Cost per tick

* **Server:** 1 Hz per nearby ship (~60 ticks between updates, spread by `body.Id % 60`). Advancing 8 dots + checking NPC gate takes **< 10 microseconds**; Dijkstra runs only on task start (< 15 microseconds on stack buffers). Zero per-tick allocations.
* **Far ships (> 400 m):** **0 ms** per tick.

## 9.7 Build order and hand tests

1. Implement `GameNetworkFlap.cs` (flap-valve `FreeSwing` and 3 s `LockCycle` state machine, lamp colours, zero-leak air guarantee).
2. Add linked Service Shell driving in ducts: 0.15 m eye headlamp, zero-g floor magnetic feet, way-marks, and `F` at cabinet/LSU hatches into service levels (`Service.json` entries).
3. Implement `GameNetworkShells.cs` (`NetShellDot[8]`, 1 Hz edge advance, NPC free-operator gate, Fault/Spare/Rounds/Charge dispatcher, materialisation at skirting flaps).
4. Add `UiServicesMap.cs` (Engineer's panel schematic, `AUTO ROUNDS` toggle, shuttle `ShellLinkPanel`, Esc chain + `SandboxLocalReset`).
5. Add `Msg.NetShells`, world save persistence, and bump `ProtocolVersion`.

**Hand tests (throwaway `--save-dir`):**

* Link into a Service Shell on Zero Day, walk from Main nook up the engineering riser into the corridor soffit, cross the frame-13 flap lock with one side vented (verify 3 s cycle and zero air loss via `--design-check --air`), and enter the LSU hatch with `F`.
* Cut a port gallery cable while an NPC Engineer is free: watch the shell leave its nook on the Services Map, splice the cut (red line clears, power returns), and return to charge.
* Assign the NPC Engineer to a station (no free crew), cut another cable, and verify shells remain docked until the player links in manually.
* Stand in the deck-0 corridor on a joined client (`--net join:IP`) and watch a Service Shell's headlamp sweep across the overhead soffit grilles.

## 9.8 Risks and open questions

* **Risks:**
* Transitioning between a `NetShellDot` and a real body at a skirting flap could clip into a player standing right beside the flap; offset spawn 0.25 m clear or wait 1 s if blocked.
* Standing-body `ShellLinkPanel` on shuttles must handle ship motion (`RideBody`/`RideLocal` for the waiting body) so the player does not slide off the panel while linked.


* **Open questions (defaults taken):**
* Linking on a shuttle: **Default:** Engineer's panel (`CActKind.ShellLinkPanel`), per `specs/cabinets.md` lean.
* Half Shell pulling whole cabinets out on rails: **Default:** deferred to a follow-up phase (out of scope for B4).
* Wear trails on busy duct floors: **Default:** deferred cosmetic decal; omitted from B4 to stay lean.
