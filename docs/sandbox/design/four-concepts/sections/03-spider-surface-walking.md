# 3. Spider shell part 2: walking any surface on magnet feet

Status: plan only, nothing is built. Everything under "today" was opened and read in the repo on 2026-11-30 (protocol 515). Anything not opened is marked UNVERIFIED. Numbers are starting points to tune.

Units: the mover's 1 g is `World.Gravity = 18 m/s2` (not 9.81). "Felt" pulls are in real units, where 1 g is `ShipGravity.G = 9.81 m/s2`. The bridge is `ShipGravity.FeltPerMover = G / World.Gravity` (0.545): a felt acceleration divided by it moves a rider. The simulation is fixed at 60 Hz (`World.TickRate`, `TickDt = 1/60 s`); a server tick may spend at most 8 ms of CPU and may not allocate.

## 3.1 What exists today

### The mover and its state

`Source/Game/World.cs` holds `struct InputCmd`, `struct MoveState` and the one entry point every side calls:

`World.Simulate(ref MoveState s, in InputCmd cmd)` picks one branch per tick: noclip, a worn MMU, `else if (s.RideUp != Vector3.Zero && ConstructRide.Step(ref s, cmd)) return;` (contraption space), else the world mover (`SweptMover` on a planet).

The server runs it with authority; the owning client predicts with it and replays it on every snapshot, so it must be deterministic. A shell changes only the capsule: `Body(in MoveState s)` scales radius and height by `ShellFrames.ScaleOf(s.Frame)`. `MoveState.Frame` is set by the server (from `Msg.Shell` on a client) and is never in a snapshot. Jump is `World.JumpSpeed (6 m/s) * ShellFrames.JumpOf(frame)`. `World.StepHeight = 0.55 m` and `SweptMover.SnapDown = StepHeight` are a person's for every frame today. `World.WalkSpeed = 6 m/s`; how a frame's `speed` field multiplies it was not traced (UNVERIFIED).

### Contraption space: riding a construct

`Source/Constructs/ConstructRideMove.cs` (888 lines). A player on a construct lives in the frame of the segment under the feet. The relevant `MoveState` fields:

| Field | Meaning |
| --- | --- |
| `ushort RideBody`, `byte RideSeg` | the construct and its segment (0 is the body, a joint's segment is a lift deck, door, turntable) |
| `Vector3 RideLocal`, `RideVel` | feet and own velocity in that segment's frame: the whole of their movement |
| `Vector3 RideUp` | their up, one direction in the construct's rest frame; zero means "not in contraption space" |
| `byte RideOn` | a moving segment under the feet that carries them inside the body's frame |
| `byte RideAir`, `RideClimb`, `Vector3 RideClimbTo` | ticks off the surface; a timed glide to a point (vaults, ladders) during which the mover does not run |
| `Vector3 RideFelt`, `bool RideFeltOn` | ship gravity: the pull felt, in the segment's frame, in felt units; the server's value |
| `Vector3 RideUpW`, `RideWorld` | world copies, not sent |

`ConstructRide.Step(ref MoveState s, in InputCmd cmd)` each tick: reads the look as `cmd.RideYaw/RidePitch` about the rider's up, builds the wish vector, calls `Gather(w, c, seg, feet, up, reach)` to collect every box and skin triangle near the rider into `SweptMover.Instance.FrameShapes`, then

```csharp
m.FrameStep(ref s.RideLocal, ref s.RideVel, ref s.Grounded, ref s.Stance, up, wish * speed, control, gravity, buttons, jumpSpeed);
```

Gravity is along `-up`, so the ship's speed, turn, roll and inversion never reach the mover. After the step it makes one capsule cast down (`m.FrameCast(..., -up, 0.1f, out n, out _, out hit)`) and calls `Landed`, and one cast along the wish (0.12 m) and calls `Walked`.

**The precedent for wall walking is already there.** A part whose `CfgKey.Grip` setting is on ("panels and floors: riders are held on it up to nearly vertical") changes the rider's up:

- `Landed`: `if (Dot(n, up) < 0.9995f && Dot(n, up) > 0.3f && FaceNormal(hit, n)) s.RideUp = n;` (a slope becomes the floor).
- `Walked`: `if (Dot(n, up) < 0.3f && GripPart(c, tag.Part) && FaceNormal(hit, n)) { s.RideUp = n; s.RideLocal = point + n * 0.02f; s.RideVel = Vector3.Zero; s.Grounded = true; }` (walking into a grip wall makes it the floor: the concave case).
- Off the grip faces, `RideUp` snaps back to `UpFor(c, ...)`, the construct's own "home" up.
- `FaceNormal` accepts only a box's face normal, never an edge's ("which would walk them round it"). It reads `FrameShapes[hit].Box`, so it is only meaningful for box shapes.

There is no convex case, no grip limit by material and no per-shell rule. That is the new work.

Other behaviour in `Step` that matters here: a rider leaves the frame (`LeaveFrame`) when airborne for more than `CoyoteTicks = 18` ticks and outside `InFrame`; a frozen (anchored) build's level floor is not ridden at all (the world mover takes over) unless the rider's own up leans more than 15 degrees from the world's; a jolt above `CrashAccel = 15 g` (grip: 30 g) throws the rider out of the frame.

### Ship gravity and magnet boots

`Source/Constructs/ShipGravity.cs` (351 lines). `SetRider(ref MoveState s, Construct c)` runs on the server after a rider's step: it takes the hull's filtered acceleration `body.Felt` (filter 0.12 s), adds the centrifugal term at the chest, and stores it in `s.RideFelt` (segment frame, felt units). With the world rule `ShipGravityMode.Deck`, the deck gives 1 g along the rider's own down and a burn only adds weight. `PersonPull(in MoveState s, ConstructWorld w, ushort seatBody, bool alive)` returns the same thing in world axes for the HUD.

`Rider(ref s, up, ref wish, ref speed, ref control, ref buttons, out push, bool boots)` turns the felt pull into the mover's gravity along `-up` plus a sideways `push`, slows walking from `SlowG = 1.5 g` and pins at `PinG = 3 g`. Magnet boots (`InputCmd.MagBoots`, one bit per command in a trailer byte, protocol 449): grounded, they zero the push, forbid jumping, multiply speed by `BootsSpeed = 0.6` and hold at least the mover's 1 g; floating within `BootsReach = 2.5 m` of a deck along `-up` they are pulled in at `BootsPull = 9 m/s2` (mover units). The spider's "torn off and re-attach" is this rule with a grip limit.

### Snapshots, prediction, lag compensation, saves

`Source/Net/Snapshot.cs`:

- Other players (`WriteFast`): a riding player adds a kind byte, then `U16 RideBody, U8 RideSeg, 3 x U24 RideLocal, 3 x U8 RideUp` (`UpByte`: signed, 1/127 per axis, about 0.5 degrees). So every client already receives every rider's up in the construct's frame.
- The owner (`WriteOwn`): `U16 RideBody, U8 RideSeg, U8 RideAir, U8 RideClimb, U8 RideFree, U8 RideGrip, U8 RideOn, Vec RideLocal, Vec RideUp, Vec RideVel, U8 feltOn [, Vec RideFelt]`. `Game/GameSnapshots.cs` (around line 225) copies these into the replay's start state, then replays pending inputs through `World.Simulate`.
- Saves (`Worlds/WorldSaveWriter.cs`): per player `U64 Key, U16 RideBody, U8 RideSeg, Vec RideLocal, Vec RideUp`; load calls `ConstructRide.Rejoin`.

### Camera today

- First person: `Player.Eye` is `Position + Sim.RideUpW * World.EyeOf(stance, scale)` for a rider (1.6 m times the frame's scale). The frame camera in `Source/App/Program.cs` (about line 2290 to 2310) builds `Matrix4x4.CreateLookAt(eyeFromOrigin, eyeFromOrigin + fwd, camUp)`; `camUp` is already a variable, and a worn MMU sets it to a rolled attitude (`_game.MmuCamera(out fwd, out up)`).
- The rider's look: `Game/GameSandboxRide.cs` keeps `_rideYaw/_ridePitch` about the rider's up. When `RideUp` changes it re-projects the current world look direction into the new frame (`ConstructRide.LookIn`), so the view direction is kept but the roll snaps in one frame.
- Third person: `Source/App/ThirdPerson.cs` (pure functions) and `Program.ThirdPerson.cs`. Sandbox only, local only (nothing sent), toggled by `ThirdPerson.Toggle(bool seated, bool piloting)`, remembered per context (on foot, in a seat). On foot: `FootCamera(q, eye, fwd, up, dist, side)` with `FootMin 1.5 m, FootMax 8 m, FootDefault 3 m, ShoulderOffset 0.5 m, CameraRadius 0.25 m`, one sphere cast a frame. Shells use the same camera with `ThirdPerson.Size = Max(1, ScaleOf(me))`, so a small shell is framed as a person, and the up passed is `GravityFrames.UpAt(eye)`, not the rider's up.

## 3.2 Proposed movement mode: "cling"

### Principle

Cling is not a new branch of `World.Simulate`. On a construct it is contraption space with the Grip-part rule switched on for every surface, decided by the frame: `ShellFrames.Clings(byte frame)` (new, an array read like `JumpOf`, filled from the new Shells.json key `"surface":"any"`). Because `MoveState.Frame` is already known identically on the server and in the owner's prediction, no command bit is needed.

Phase A2a covers constructs (ship skin, decks, parts, anchored bases). Phase A2b covers terrain and map geometry (cave roofs), which needs a world-space up outside any ride frame and is described in 3.6.

### New state

| Field (MoveState) | Size on the owner's wire | Meaning |
| --- | --- | --- |
| `byte Cling` | 1 byte | bits 0-1 state: 0 walking, 1 rolling over, 2 torn off, 3 anchored (set by the cutter, section 4); bits 2-3 surface class under the feet (steel, spine, friction); bit 4 "jumped off on purpose" |
| `Vector3 RideClimbUp` | 3 bytes (`UpByte`) only while `RideClimb > 0` and Cling state is 1 | the up at the end of a roll-over |
| `byte LegsLost` | 1 byte | from shell wear (`GameShellWear.cs`, UNVERIFIED how limbs are counted); the grip and pace factors must be the same in prediction |

Nothing else is new: `RideUp`, `RideLocal`, `RideVel`, `RideClimb`, `RideClimbTo`, `RideFelt` are reused.

### Per-tick step (inside `ConstructRide.Step`, guarded by `ShellFrames.Clings(s.Frame)`)

1. **Pull.** `pull = s.RideFeltOn ? s.RideFelt : -UpFor(c, ...) * G` (segment frame, felt units). Note the second term: under the Deck rule today a rider's 1 g is along their own down, which would glue a spider to any wall for free. A clinging frame takes the deck's 1 g along the construct's home down instead, so walls and ceilings cost grip as the spec says.
2. **Split.** `away = Max(0, Dot(pull, up))` (pulling it off the surface), `into = Max(0, -Dot(pull, up))`, `along = |pull - up * Dot(pull, up)|`.
3. **Grip.** `grip = GripG[class] * (1 - 0.15 * LegsLost)` in g:

| Surface class | Decided from | Grip | Pace |
| --- | --- | --- | --- |
| Steel | part material steel, Ship Designer skin and decks | 4.0 g | 1.0 |
| Spines | rock, ice, concrete, terrain | 1.5 g | 0.7 |
| Friction | glass, rubber, wood | 0.4 g | 0.6 |
| Each leg lost | | -15% | -10% |

   The class comes from the part under the feet (`_tags[hit].Part`, then its def). Which def field names the material was not checked (UNVERIFIED); default: a lookup by the part's main recipe material, cached per def at load, with steel as the fallback for design skin.
4. **Hold or tear.** If grounded and `away <= grip * G`: gravity passed to `FrameStep` is `Max(into / FeltPerMover, World.Gravity)` (the magnets hold at least the mover's 1 g, exactly as boots do), `push = 0`, and `speed *= pace * (1 - 0.1 * LegsLost) * (1 - 0.7 * Min(1, along / (grip * G)))`. Walls and ceilings (`Dot(up, home) < 0.7`) use the frame's wall speed (0.7 against 0.9 on floors). The person's `PinG = 3 g` pin is replaced by this rule for clinging frames.
   If `away > grip * G` for 3 ticks in a row (the felt value is already filtered over 0.12 s): **torn off**. `Grounded = false`, state 2, `RideVel += pull / FeltPerMover * TickDt`, and from then on `Rider`'s ordinary floating branch applies (drift 2 m/s, `DriftControl 1.5`).
5. **Move.** `FrameStep` as today, but with a step height of the frame's `climb` (0.15 m) and a snap-down of 0.05 m. Today both are 0.55 m for every frame; a 0.25 m drone that snaps 0.55 m down would be dragged round convex edges by the mover and fight the roll-over. This needs a per-frame value in `SweptMover` (a field set by `BodyScope`).
6. **Under the feet** (`Landed`): the existing slope rule, with `Clings` in place of `GripPart`, and the lower bound dropped from 0.3 to 0.1.
7. **Concave** (`Walked`): the existing wall rule with `Clings` in place of `GripPart`, refused when the new face's `away` would exceed its grip (it bumps the wall instead of climbing it). The sim snaps as today (`RideUp = n`, feet at `point + n * 0.02`, velocity zero); the camera smooths it (3.4).
8. **Convex roll-over.** Trigger: grounded last tick, not grounded after `FrameStep`, wish not zero, state 0. Probe: one `FrameCast` from `feet + wishDir * 0.10 - up * 0.15` along `-wishDir` for 0.35 m. If it meets a face whose normal `n2` has `Dot(n2, up) < 0.9` and whose grip rule holds: enter state 1 with `RideClimbTo = hitPoint + n2 * 0.02`, `RideClimbUp = n2`, `RideClimb = Ceil(angle(up, n2) / (9 rad/s * TickDt))` (a 90 degree edge is 11 ticks, 0.18 s), `RideVel = 0`. The existing climb glide moves the feet; at its end `RideUp = RideClimbUp` and state 0. If the probe finds nothing (a plate's free edge thinner than the probe, the end of an antenna) the drone stops at the edge: the step is undone (`RideLocal` restored, `Grounded = true`). It never walks off into space by accident.
9. **Re-attach.** State 2, within `ShipGravity.BootsReach` (2.5 m) along `-up`, and bit 4 clear: the existing boots pull (`BootsPull = 9 m/s2`) applies without needing `cmd.MagBoots`. If nothing is within reach after `CoyoteTicks` it leaves the frame through the existing `LeaveFrame` and falls or drifts in the world. Boarding again from the world uses the existing landing path (`ConstructRide.cs`, `Join`; not traced in detail, UNVERIFIED) with the landed face as its up.
10. **Jump.** Allowed (boots forbid it; the spider's spec says jump pushes off on purpose). `1.8 m/s` along up (6 x 0.3). It sets bit 4 for 45 ticks so the pull-back does not cancel the jump at once; in 0 g that carries it 1.35 m, still inside reach, so letting go of Jump brings it back, and holding Jump keeps bit 4 set and lets it drift away.

## 3.3 Wire, prediction and remote players

- **Commands:** no change. The look is already `RideYaw/RidePitch` about the rider's up.
- **Owner snapshot (`WriteOwn`):** after the ride block, when the frame clings: `U8 Cling, U8 LegsLost`, and `3 x U8 RideClimbUp` while rolling. 2 to 5 bytes a snapshot for the one player in a spider.
- **Other players (`WriteFast`):** unchanged on constructs: `RideUp` is already there as 3 bytes. Remote spiders are drawn from `p.SnapRideUp` (`Game.cs` line 1221) with a render-side slerp at 9 rad/s so a roll-over looks continuous. Anchored and torn-off poses for others ride on the shell action state that section 4 adds, not on movement.
- **Protocol:** `ServerBrowser.ProtocolVersion` 515 goes to the next number with a history comment line. This is one bump shared with the frame and module list change of part 1 if they land together.
- **Prediction:** every input to the rule is either in the owner's snapshot (`RideFelt`, `Cling`, `LegsLost`, `RideClimb*`) or derived the same on both sides (the part under the feet, its material class, the frame). The tear-off counter (3 ticks) lives in bits 5-6 of `Cling` so a replay resumes mid-count. Mispredictions to expect: a tear-off under a burn that starts between snapshots (the client's `RideFelt` is up to one snapshot old); the server's state wins and the correction is a small pop, the same as boots today.
- **Saves:** no format change. `RideUp` and `RideLocal` are saved already; `Cling` is not saved, so a spider saved mid-roll loads standing on the face it left.

## 3.4 Camera, first and third person

Karl's addition: first person and third person, switchable.

- **Smoothed up.** A local `_clingUp` (in a new `Program.SpiderCamera.cs`, following the partial-class rule) slerps towards the rider's world up (`Sim.RideUpW`, or the roll's interpolated up) at 9 rad/s and is written to `camUp`, the same hook the MMU uses. The existing re-projection in `GameSandboxRide` keeps the look direction over an up change, so only the roll needs smoothing.
- **Keep horizon level** (a setting, default off): `camUp` is the construct's home up (or the planet's up) instead, unless the look is within 18 degrees of that axis, where it falls back to the smoothed up to avoid a flip.
- **First person eye:** `Player.Eye` gives 1.6 x 0.2 = 0.32 m above the feet, which is above the 0.25 m body. The optics head is low and forward: 0.12 m along up and 0.10 m along the flat look, clamped by one short ray so it cannot enter a wall. Near plane stays 0.05 m. UNVERIFIED: whether a per-frame eye offset exists for other shells; default is a new field pair in Shells.json (`"eye":[up, forward]`).
- **Third person:** a third remembered context ("spider") in `ThirdPerson.Toggle`. `Size` is the frame's scale for clinging frames (today `Max(1, scale)`), giving distance 0.4 to 2.0 m, default 0.8 m, shoulder 0.1 m, `CameraRadius` 0.06 m, and the up passed to `FootIdeal` is `_clingUp` instead of `GravityFrames.UpAt(eye)`. The aim rules (`AimOrigin`, `AimTarget`) are unchanged, so the cutter and stinger still start from the eye.

## 3.5 Cost per tick

| Item | Where | Cost |
| --- | --- | --- |
| Gather | exists for every rider | unchanged in kind; the reach term is `speed * dt + StepHeight + SnapDown + 0.7` (about 1.9 m today); with the per-frame step and snap it is about 1.0 m, so a spider gathers fewer shapes than a person |
| Down cast and wish cast | exist | unchanged |
| Edge probe | only on the tick the footing is lost | one `FrameCast` |
| Re-attach cast | only while torn off | one `FrameCast` (the boots' cast) |

So a steady walk costs the same as a person riding today, and nothing allocates (`FrameShapes` and `_tags` are reused buffers). The real cost per rider step was not measured for this plan (UNVERIFIED); the measure to take is the existing `--ride-check` on the biggest ship, with 8 spiders, lying on a slope, as the performance rule asks.

**Off-screen.** A spider with nobody linked is a parked shell, not a player: it has no `MoveState` step at all. It becomes data on its construct (body id, segment, local position, up, as the shell stand-ins already hold; `GameShellStandIns.cs`, UNVERIFIED in detail). Default: an unlinked spider is treated as anchored and is exempt from the grip test, so no tick ever looks at it. On the service network's Plan view it is one dot on the edge or node nearest its local position (section on the network).

## 3.6 Phase A2b: terrain and map geometry

Outside a construct `RideUp` is zero and the world movers use `GravityFrames.UpAt(position)`. Cave roofs and rock walls need a new world-space `Vector3 ClingUp` (3 bytes in both snapshots under a new kind byte in `WriteFast`) and a branch in `World.Simulate` that gathers map collision into `FrameShapes` and runs the same `FrameStep` and grip rule, with the pull `ShipGravity.WorldPull(position) * FeltPerMover`. Whether map collision can be gathered that way cheaply is UNVERIFIED, so this is a later step; until then the spider walks terrain as the Service Shell does.

## 3.7 Failure cases

| Case | What happens today | Plan |
| --- | --- | --- |
| Ship Designer skin against part boxes | `AddSkin` adds hull skin as triangles; "a ship's skin stands off its rooms' boxes by up to metres". `FaceNormal` reads `.Box` and is wrong for a triangle | give `ContactShape` a kind test; for triangles accept the triangle's own normal, and at a shared edge between two skin triangles less than 35 degrees apart blend rather than roll over, so a curved hull is a smooth walk and not a roll-over at every facet |
| Moving parts (lift decks, turntables, hinges) | `RideOn` carries a rider on a moving segment; `Landed` re-bases the velocity | unchanged; the grip test adds the carrier's acceleration only through `RideFelt` (it does not include a segment's own motion: a fast hinge will not shake a spider off; accepted) |
| Doors | a door leaf is a segment; `Walked` records `_wallBody` so the server swings it | a spider on a sliding leaf rides it via `RideOn`; a spider in the frame as it closes is pushed by the mover's depenetration; a crush kill is not planned here |
| Seams between bodies (a docked craft, a Limpet on a hull) | `Landed` joins the other construct with `UpFor(other)` unless that face is not walkable from it, when it takes the face | for clinging frames always take the face normal; test at a docking collar under relative motion |
| Ship under burn or spin | `SetRider` includes the burn and the centrifugal term at the chest | the 3-tick rule; 5 g forward tears it off forward skin, 2 g holds at about 0.65 pace |
| Crash | above 15 g the frame throws the rider | unchanged; the spider is torn off |
| Anchored (frozen) builds | a level floor is the world's; a leaning up keeps the frame | walls and ceilings of a frozen base work in A2a; its level floor hands over to the world mover and back, which is a seam to test |
| Capsule shape | the capsule is along up, height 0.2 x a person's | flat spider in a tall thin capsule: it fits its 0.3 m hole only if the capsule is at most 0.3 m in every axis; check `World.PlayerHeight * 0.2` (UNVERIFIED value) |

## 3.8 Build order

1. `ShellFrames`: parse `surface`, add `Clings(frame)`; per-frame step and snap in `SweptMover` through `BodyScope`. Hand test: the Service Shell is unchanged.
2. `Landed` and `Walked` generalised from `GripPart` to `Clings`; triangle-aware `FaceNormal`. Hand test: floor to wall to ceiling inside a room.
3. The pull, grip table and tear-off; re-attach; jump. Hand test: a 2 g and a 5 g burn.
4. Convex roll-over with `RideClimbUp`.
5. Wire: `Cling`, `LegsLost`, `RideClimbUp` in `WriteOwn` and the replay; protocol bump.
6. Camera: smoothed up, level-horizon option, eye offset, third-person context.
7. Remote view: slerped up, six-leg foot placement.
8. A2b terrain.

No self-test sections are added (project rule: tests only when asked).

**Hand tests.** `--ride-check [BLUEPRINT,...] [--speed V] [--turn DEG/S]` exists and walks a player round moving ships, reporting frame lapses; extend it with `--cling` (C#, in the game, per the helper-script rule) to walk a spider over a hull edge, onto a wall and a ceiling, and report every tick where up changed, the grip margin and any tear-off. `--design-check NAME --gaps` before and after on Karl's designs, since step 2 reads skin triangles. In a window: `--window-shot OUT.png --design NAME --do "..." --net host` and again with `--net join:IP`; the `--do` verbs for linking into a shell were not checked (UNVERIFIED) and may need one new verb.

## 3.9 Risks

- The Grip-part path is old and lightly used; generalising it to every surface exposes every odd collider in every part (probability high, cost medium). Mitigation: the stop-at-edge fallback, and a log line whenever a roll-over probe fails.
- Curved Ship Designer skin faceting makes the up jitter (camera shake). Mitigation: the 35 degree blend and the smoothed camera up.
- Determinism: the 3-tick counter, the material class and the leg count must all be in the replay's start state, or the client rubber-bands at every tear-off.

## 3.10 Open questions, with the default taken

| Question | Default |
| --- | --- |
| Is the frame's `speed: 0.9` a multiplier of a person's 6 m/s (5.4 m/s) or should the spider dart at the mock-up's 1.5 m/s? | 1.5 m/s on floors, 1.2 m/s on walls and ceilings; express it as `speed: 0.25` if the field is a multiplier |
| Does an unlinked spider on a wall hold through a burn? | Yes: parked means anchored, no grip test |
| Does jump work on walls and ceilings, or only floors? | Everywhere; it is the deliberate push-off |
| Camera roll default | Rolls with the drone; level horizon is the option |
| Terrain walking (A2b) in the first release? | No: constructs first |
