# 1. Overview and shared architecture

This section sets the scene for the rest of the document. It says what the four features are, how they fit the game, which words mean what, in which order the work lands, and which decisions are shared by more than one feature. A reader with no access to the repository should be able to follow every later section after reading this one.

Everything marked "checked" was opened in the code on 2026-11-30 at protocol 515. Anything not opened is marked UNVERIFIED.

## 1.1 The game in one paragraph

Call of Slop is a C#/.NET 10 multiplayer survival sandbox built on the BRUTAL framework (GLFW, OpenGL 4.6, RakNet, ImGui, OpenAL). One player hosts a listen server and friends join it. The simulation runs at a fixed 60 Hz (`World.TickRate = 60`, `Source/Game/World.cs:138`). Everything in the world is made of modular parts joined into rigid bodies called constructs. Ships are no longer made part by part: since 2026-11-26 they are drawn in the Ship Designer (`Source/ShipDesigner`), which exists twice, as a screen in the game and as a web page, both running the same C# library. The game mode is Sandbox, in Survival or Creative, set in one star system of five planets. The direction for Survival is logistics: mining ships, refineries, then combat ships.

## 1.2 The four features

| # | Feature | One-line goal | Why it belongs in Sandbox/Survival |
| --- | --- | --- | --- |
| 1 | **Spider Saboteur shell** | A 0.25 m six-legged remote robot that walks on any surface, cuts 0.3 m holes through hulls with a laser on a boom, and stings cables, machines and suits. | Boarding and sabotage between small groups of friends: a quiet way into a ship that makes the air model, the cables and the alarm panel matter. |
| 2 | **Service network** | A graph of crawlways, ducts, risers and chases inside every designed ship, where the power and data cables run and where tiny Service Shells travel. People never enter it. | Gives ships an inside that can be damaged, cut and repaired, and gives the Engineer's seat real work. |
| 3 | **Hull cabinets** | 0.5 m wide columns of fitted cabinets along the hull's inner wall (batteries, fuel, water, O2, scrubbers, lockers and so on, 17 fills), with their backs to the service network. | Small ships get working systems without a room for each. Cabinets feed the existing air, power and fluid systems. |
| 4 | **Ship logistics** | Items move by themselves inside one ship, from stores to ready stocks (gun ready boxes, galley, med bay, life support), by pneumatic tube or keel rail tote, along the service network. | Supply inside a ship becomes a thing an enemy can cut and a crew must keep up. It only moves items; it makes nothing. |

The four share one spine: the service network (2). Cabinets (3) plug into it, logistics (4) rides it, and the spider (1) attacks it. The spider's own first phases (the frame, walking, cutting) do not need the network at all, which is what lets two machines build in parallel.

## 1.3 Glossary

| Term | Meaning | Where in code (checked unless marked) |
| --- | --- | --- |
| **Construct / body** | A rigid body made of parts. A ship is one construct. | `Source/Constructs/Construct.cs` |
| **Part / def** | One placeable piece, defined in JSON under `Constructs/Parts`, mostly written by C# generators in `Source/PartKit`. Some defs are made at run time and have no shared id; they travel on the wire by a text key. | `ConstructParts` |
| **Shell (robot shell)** | A robot body a player drives remotely. The player's own body stays in the chair. | `Source/Game/GameRobotShell.cs` (`ShellEnter`, `ShellReturn`, `ShellLinkSeconds = 2`) |
| **Frame** | A shell's body type. A row in `Constructs/Shells.json` `frames`. The row's index is its wire byte. Today: 0 Standard (scale 1), 1 Mining (1.5), 2 Half (0.5), 3 Construction (2.8), 4 Service (0.1). The Spider is frame 5. | `Source/Constructs/ShellFrames.cs` (28 KB) |
| **Module / slot** | A fitted piece of a shell (head, pack, arm tool, leg). Six slots in wire order: head, back, leftArm, rightArm, leftLeg, rightLeg (`SlotCount = 6`). A module's index in `modules` is a wire and save byte. Fitted modules are stored on the shell part as hidden settings `CfgKey.ShellKit0..2`, one byte per slot, two per setting. | `ShellFrames.cs`, `ConstructConfig.cs:225` |
| **Pod** | A box a shell docks in to store and charge. Classes by shell height: Micro 0.3 m, Tiny 1 m, Small 2 m, Medium 5 m, Large 15 m, Huge 30 m. A shell fits when its class is at most the pod's. A Spider at scale 0.2 stands 0.36 m and so is Tiny. | `Source/Constructs/ConstructShellPod.cs` |
| **Shell Control Chair** | The seat a player links from. Range 3000 m. Linking takes 2 s and unclamps a docked shell; F on a free dock from inside the shell clamps it and returns the player. | `ShellParts.Chair()`, PR 259 |
| **Design** | A Ship Designer document: hulls, rooms, pieces, as JSON (`ShipDesign.cs`). It is the source of a ship. Shipped ones live in `Constructs/Designs` (New Horizon is the reference). | `Source/ShipDesigner/ShipDesign.cs` |
| **Blueprint** | The older format: a build script of parts. Buildings, vehicles and the Zero Day frigate are blueprints. New ships are never blueprints. | `Constructs/Blueprints` |
| **Piece kind** | One placeable thing in the Ship Designer (a seat, a window, a locker, a light switch). `record PieceKind(string Name, string Group, string Where, string? Socket, string Needs, string Desc, Action<DesignMesh> Draw)`. All kinds are gathered in `PieceKinds.All`; the web page receives the list as a catalogue, so a new kind usually needs no page edit. | `Source/ShipDesigner/PieceKinds.cs:7` (20 KB) |
| **Element** | What a design becomes in the game world: meshes with collision, built by `Constructs/DesignParts*.cs`. Two peers must build the same elements from the same design, which is why a mesh change is a protocol bump even when no message changes (see protocol 515's note). | `DesignParts.Pieces.cs` `RegisterPieces` |
| **Compartment / air model** | Each sealed room of a designed ship holds air. Air vents through holes, open doors, broken windows and mesh leaks, and is refilled from the ship's stock by a Life Support Unit. Stock unit is 0.1 kg (`ShipAir.Kg`); a person costs 0.5 units a minute. Near people a body's rooms step 10 times a second, spread across ticks; far from everyone they step every `FarSeconds` by the same exact rule, so the result is the same. | `Source/Constructs/ShipRooms.cs`, `ShipAir.cs`, `DesignParts.Air.cs` |
| **Hole (air)** | `CfgKey.Hole`: a hidden number setting (0 to 100) on a compartment wall, a lift cell or a tank, counting the leak area hits made. It is what the air model reads. | `ConstructConfig.cs:665, 912` |
| **Hole (real)** | A hole you can pass through in a steel part: the part is swapped for a run-time def "Holed (BASE \| tunnels)", at most 4 per part (`HullHoles.MaxHoles = 4`), sent by key. | `Source/Constructs/HullHoles.cs` (45 KB) |
| **Network node** | A point in the service network: junction, hatch, nook (where shells park), flap valve, tube diverter. About 60 per ship. | New: `ShipNetwork.cs` |
| **Network edge class** | The kind of run between two nodes. It fixes the cross-section and what may travel there. See the table below. | New |
| **Ready stock** | A small store at the place of use that logistics keeps topped up. | New: `ShipLogistics.cs` |
| **Tune** | A cabinet's or system's maintenance state that Service Shell rounds restore. UNVERIFIED as an existing value; treated as new. | New |

**Edge classes of the service network**

| Class | Where it is placed | Section | Carries |
| --- | --- | --- | --- |
| Keel crawlway | Double bottom 1.1 m or deeper | 0.9 x 0.8 m, rail to port | Shells, cables, rail totes, tube |
| Double bottom | Shallower double bottom | Duct | Shells, cables |
| Side gallery | A room stops 0.35 m or more short of the hull | Duct, or crawlway when marked | Shells, cables |
| Soffit duct | Corridor ceiling dropped 0.3 m | 0.3 x 0.3 m, 0.22 m gauge | Shells, cables, tube |
| Dorsal duct | 0.45 m or more above the top deck | 0.3 x 0.3 m | Shells, cables |
| Riser | Between decks | Crawlway size, rungs every 0.25 m | Shells, cables, hoist |
| Chase | Behind a cabinet run | Cabinet depth | Shells, plug panels |
| Ledge | Top of a cabinet run | Open | Shells |
| Sill duct | Under a door | Duct with a flap valve | Shells, cables |

## 1.4 Dependency graph and build order

Two tracks. Track A is the spider. Track B is the network, cabinets and logistics. They touch different files until cables and holes.

```
A1 frame+parts ──> A2 surface walk ──> A3 ring/line cuts ──> A5 later items
        └─────────────────────────────> A4 stingers ─┐
                                                      │ (cable cut state)
B1 network data+layer ──> B2 pieces+cables ───────────┤
            └───────────> B3 cabinets ──┐             │
                          B2 + B3 ──────┴─> B4 shells in network ──> B5 logistics
```

| Order | Machine 1 (Track A) | Machine 2 (Track B) | Protocol bump | Meets the other track at |
| --- | --- | --- | --- | --- |
| 1 | A1 Spider frame, modules, six-leg rig, Tiny pod docking | B1 Network as design data, auto-routing, Service layer in Plan, `--design-check --network` | A1 yes (new frame and module bytes). B1 yes if the design's elements change; a data-only B1 still changes the design file, so yes by default | Nothing |
| 2 | A2 Walking on walls and ceilings, per-player up vector on the wire | B2 Network pieces (ducts, grilles, flaps, risers, nooks) and cable routing with the cut state | Both yes | Nothing yet |
| 3 | A3 Ring and line cuts, kerf leak, plug | B3 Hull cabinets (with the crew-versus-racks fix first) | Both yes | **A3 cuts cables: uses B2's cut state** |
| 4 | A4 Stingers | B4 Service Shells walking the network, dots on edges | Both yes | A4 cuts and shorts through the same cut state |
| 5 | A5 (later: skin holes with flying plug, contact sensor, patches) | B5 Logistics | B5 yes | Patches shared with bore and breach holes |

Rules for running two machines:

- Each phase is one pull request from one builder agent in its own git worktree and branch. A builder takes a whole phase, not a slice of one.
- Agents that touch the same files run one after another. The known shared files are `Source/Net/ServerBrowser.cs` (the protocol number), `Source/Net/Net.cs` (`enum Msg`), `Constructs/Shells.json`, `ShellFrames.cs` and `ConstructConfig.cs` (`CfgKey`). Track B touches the shell files only in B4.
- Merge order within a row does not matter. Across rows it follows the arrows. B2 should merge before A3 starts its cable step; if it has not, A3 ships with the existing link break and a follow-up PR moves it to the cut state.
- Review rule (Karl, 2026-11-28): every one of these phases is a feature, so each gets the `merge-reviewer` agent and its findings settled, and `look-critic` on pictures where looks change. Small fixes merge once CI passes.

## 1.5 Shared decisions

### Cable cut state (spider and network)

One state, defined once, in B2. A cable is not a part. It is a property of a network edge: each edge holds a small fixed set of cable runs (power, data, and for logistics the tube and rail), and each run has one bit, cut or whole. Proposed storage: one byte per edge on the ship's body, bit 0 power, bit 1 data, bit 2 tube, bit 3 rail, bits 4 to 7 spare. At about 60 nodes and under 128 edges per ship that is at most 128 bytes a ship, saved with the body and sent only on change (edge index u8, new byte u8).

Who writes it: weapon hits on a duct (B2), the spider's laser crossing a run (A3, 1 to 2 s), the stinger (A4), and a Service Shell splice that clears it (B4). Who reads it: power and data feeds (re-run Dijkstra on change only, never per tick), logistics routing (B5), the Engineer's services map (B4). The rule "whichever of A3 and B2 lands first defines it" in the first-cut plan is replaced here by "B2 defines it"; A3 has a fallback.

### Holes: three kinds, kept apart

| Kind | What it is | Used by |
| --- | --- | --- |
| Leak count | `CfgKey.Hole` on a compartment wall. Area only, no geometry. The air model already reads it. | Spider pierce (5 mm) and kerf (length x 3 mm), from A3 |
| Real hole in a part | `HullHoles`, at most 4 per steel part, run-time def sent by key | Spider's 0.3 m plug on part-built ships, A3 |
| Real hole in designer skin | Does not exist. Skin is a mesh element, not a part. | A3 ships a scorch-ring decal that vents as a leak of the plug's area (0.07 m2). A real opening with a flying plug is A5 |

The spider never cuts a hole under itself: the cut centre is 0.41 m ahead of its nose on a telescoping boom.

### Wire bytes: append only

Indices are bytes on the wire and in saves, so nothing is ever inserted or renumbered:

- `frames` and `modules` in `Constructs/Shells.json`: new rows at the end (Spider is frame 5; Cutter Laser, Stinger Limb and Leg Bank follow the last module, Sprayer Arm).
- `enum ShellModuleKind : byte`: new values at the end (`laser`, `stinger`, `leg-bank`).
- `enum Msg : byte` in `Source/Net/Net.cs`: new messages after the current last one, `Intel`.
- `CfgKey`: new keys at the end. UNVERIFIED that `CfgKey` values are saved by number; treat as append only regardless.
- Flags bytes: a new bit takes the next free bit, and at a merge every flags byte and `(byte)` cast is read by hand, because two branches taking the same bit show no text conflict.

### ProtocolVersion bumps and merge renumbering

`public const ushort ProtocolVersion = 515;` (`Source/Net/ServerBrowser.cs:889`). A peer with a different number is refused at join. Every wire change, and every change that makes a design build different elements, adds one to it and adds a comment line to the history above the constant saying what changed. A commit hook refuses a wire change on a branch that has not bumped it.

With two tracks open, both branches will write "516". The rule: the branch that merges second renumbers itself to main's number plus one and moves its comment line under the other's. Nothing else refers to the number. One bump per phase, not per commit.

### Game and web designer, like for like

The web designer is not a port. `tools/ship-designer/ShipDesigner.Web.csproj` is a `Microsoft.NET.Sdk.WebAssembly` project whose only sources are `<Compile Include="../../Source/ShipDesigner/**/*.cs" />` plus a 1.5 KB `Api.cs` that exposes one `DesignSession` through `[JSExport]` (`Scene`, `Apply(string command)`, `Undo`, `Redo`, `Save`, `Handles`, `Menu`). The page, `wwwroot/index.html` (269 KB, three.js), sends text commands and draws the JSON scene that comes back. The game's own editor screens (`Source/UI/UiShipDesigner*.cs`) call the same `DesignSession`. The built page is published as a claude.ai Artifact with the `.wasm` files.

What follows for this plan:

- Any file added under `Source/ShipDesigner` is in both automatically. So the network (`ShipNetwork.cs`, routing), the cabinets (`DesignCabinets.cs`) and the service pieces (`DesignService.cs`) all live there, and must not use anything the browser lacks: no file access, no threads, no game types, no new reflection.
- UI is written twice: a Service checkbox goes into `index.html` beside the existing Plan checkboxes (`pgrid`, `plabels`, `phull`, `pperson`) and into `UiShipDesignerPlan.cs`. The Plan has no layer system today, so this checkbox is the first layer.
- Statics on the mesh path are reset in `DesignSession`'s `finally`; caches carry every input in their key and have a size cap.
- Run-time behaviour (cut state, shells as dots, logistics) lives outside the library, in `Source/Constructs` and `Source/Game`, and reads the network from the design.
- Before and after any mesh change: `--design-check FILE --gaps` and `--air` on Karl's designs and New Horizon.

### No parts production

Another developer (TwitchTheSniper) owns factories, refining and assembling. Logistics moves finished items between stores and ready stocks inside one ship. It adds no recipes that transform items, no machines that make parts, and no cross-ship trade. The only new recipes are the build costs of the new parts themselves (for example Spider Shell: steel 6, copper 3, rubber 1, Circuit Board 1, 18 s).

### Scale to data points ("dots on edges")

The hard limit is 8 ms of CPU per server tick with no allocations per tick, measured on the biggest ship. So nothing in the network exists as a simulated body unless a player can see or touch it.

| Thing | When someone is near or linked | Otherwise |
| --- | --- | --- |
| Service Shell in a duct | A body, only in a room or service level, when linked, or when a player is near a grille | A record: edge index (u8), position along it (0 to 1), speed, task. Moved by arithmetic on a slow cadence |
| Tube carrier, rail tote | Drawn from the same record | Edge, position, item, destination. At most 6 carriers and 3 totes in flight per ship |
| Ready stocks on a ship nobody is near | Counted per item | A rate on a timeline: stock at time t is computed when next read, as the air model does for far ships |
| Cables | Drawn on brackets by the client from the design | One byte per edge |
| Spider kerf | A decal and a leak number | The leak number only |

Routing (Dijkstra over about 60 nodes) runs on change, not per tick. Per-ship work is spread across ticks by body id, as `ShipRooms` already does. Joined clients receive records and changes, never per-tick positions of off-screen shells; the client moves a dot from the record.

### Host and joined client

The host is the authority for everything: cut state, holes, grip and tear-off, logistics decisions. A client predicts only its own movement, as today. The spider's up vector therefore goes into the input-predicted move state and the snapshot. `Snapshot.cs` already carries a rider's up as three bytes (`RideUp`, protocol 130), which is the model to follow. Every phase is tried on a joined client (`--net join:IP`) as well as the host.

### Saves

Network data is part of the design JSON. Run-time state (cut bytes, shell records, carriers, stocks, kerfs in progress) is saved with the ship's body in the world save (`Source/Worlds`). No new save file is planned, so the save-file lists are untouched. If a later section adds one, it must be added to `SavePaths.SaveFiles`, `tools/package.ps1`, `tools/MIGRATING.md` and `.gitignore` in the same commit, or the commit hook refuses it. There is no backwards compatibility promise for designs, but a design saved before B1 must still load: a missing network is routed automatically on load.

## 1.6 Constraints an outside reader must know

| Constraint | What it means here |
| --- | --- |
| 60 Hz fixed tick, 8 ms CPU per server tick, no per-tick or per-frame allocations | Covered by 1.5 "Scale to data points". Per-body work is bounded whatever the ship's size. |
| Mover gravity is 18 m/s2 (`World.Gravity = 18f`), not 9.81 | UNVERIFIED which value the spider's "g" grip figures (4 g steel, 1.5 g rock) use. Default taken: 1 g means the felt-pull unit of `ShipGravity.PersonPull`, the same unit the HUD's felt-g readout shows, so a "5 g burn" on the readout tears a spider off steel. |
| Data first | Numbers go in JSON (`Shells.json`, a new `Constructs/Logistics.json`), not code. A bad file is refused with a reason, never half loaded. |
| Generators, not outputs | Part files are written by `Source/PartKit` generators (`--gen-parts NAME --check`). Nobody edits the output. Helper tools are C# commands in the game, never new Python. |
| Tests only when asked | No new self-test sections. Each phase is tried by hand in a throwaway run (`--save-dir`), using check commands (`--design-check`, `--ride-check`, `--window-shot --do "..."`), and reports what was not verified. New check commands (for example `--design-check --network`) are allowed; they are tools, not suite sections. |
| Try it as the player does | Through the whole chain, on host and client, on the biggest ship, and in a window picture of the thing running. In the cloud container windows run under xvfb with software GL. |
| Nothing fails silently | A dropped piece, route or packet writes a log line. Refusals are read in `callofslop.log`. |
| What opens, closes | Any new panel that takes the mouse (the services map, the cabinet fit panel) joins the Esc chain and the local reset in the same change. |
| No coplanar faces | Touching boxes are offset 2 to 5 mm. This matters for cabinets against the inner skin and ducts against walls. |
| Run-time parts have no shared id | A holed part is read through its def and sent by key, never by index. |
| Player text is ASCII; docs use British spelling | |
| Never contact the BRUTAL author's servers | Builds use `--no-restore`. |
| Archived modes | Arena modes and Zombies are not worked on, but their code must still compile. |
| Maps and terrain belong to another developer | Spider grip on terrain reads surfaces; it changes nothing in terrain code. |

## 1.7 Open questions, with the default taken

| Question | Default in this plan |
| --- | --- |
| Six or eight spider limbs | Six legs plus two stingers |
| Spider power options | Pack only; battery and RC engine deferred |
| Punch variant (ram) | Deferred; laser only |
| Suit puncture | A slow leak, about 60 s of air |
| Real holes in designer skin | Decal that vents now; real opening in A5 |
| Who defines the cable cut state | B2, one byte per edge |
| Power board column's role | Breaker panel plus shore inlet, one at each end of a run |
| Crawlway dressing from the concept page | Decoration only |
| Hand-send tube port | None |
| Torpedo loading | Stays cargo |
| Guns with an empty ready box | Stop firing |
| Linking to Service Shells on a shuttle | Through the Engineer's panel |
| What "g" means for grip | Felt-pull units (see 1.6) |
