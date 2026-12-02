# The frame-rate benchmark

A fixed tour of the game's busiest places, measured on a real GPU, written as JSON so two runs can be compared. Use it
before and after any change to what is drawn or ticked every frame, on the user's Windows PC (the cloud box has a
software renderer: its numbers say nothing about a real frame).

```
CallOfSlop.exe --bench [SPOTS] [--out FILE.json] [--frames N] [--settle N] [--size WxH] [--shots] [--storm] [--trace-ticks MS] [--trace-frame]
CallOfSlop.exe --bench-compare BASE.json NEW.json [--noise PCT]
```

- `--bench` with no file runs `tools/bench/glacier.json` (found by walking up from the exe): the Glacier world in
  survival on the any-map start, no cold storm (`--storm` keeps it), VSync and every frame cap off,
  a 1600x900 window. For each spot it flies the camera there, waits `settle` frames (900) for streaming and the GPU to
  settle, then measures `frames` frames (900). About 65 s on the 4070 Ti. It opens a window on the user's screen and uses
  a throwaway copy of the saves.
- The result goes to `bench-results/<spots>-<date>.json` in the repo (ignored by git), or `--out`. It is written again
  after every spot, so a crash keeps the spots done. Each spot also prints a `[bench]` line to the log.
- `--bench-compare` prints each spot side by side: median and mean fps, the 99th percentile frame, GPU ms, CPU render and
  game ms, draws, and the five CPU areas or GPU passes that moved most. A spot is **WORSE** when its median fps fell past
  the noise (5%) or its 99th percentile rose past twice that. The exit code is the number of WORSE spots.

## Slow ticks: `--trace-ticks MS`

`--bench --trace-ticks 2` traces every server tick of 2 ms or more while a spot is measured: its six slowest sections
(the game's `AllocProfile.Mark` sections: the server tick's steps, each bot's think, perceive, steer and movement,
`move: gather` and `move: walk` in the capsule mover, the Sandbox tick's parts and each machine's step) go to the log as
`[bench] SPOT slow tick N, 8.33 ms: bot: movement 7.84, ...` and into the spot's `slowTicks`. The marks cost a bool test
when the trace is off, but timing every one of them while it is on slows the frame: use it to find a spike, not for the
numbers you compare. To look deeper, add an `AllocProfile.Mark("...")` where the time goes.

## Where the frame goes: `--trace-frame`

`--bench --trace-frame` times every marked section over each spot and prints the slowest as ms a frame (`[bench] SPOT
sections (ms a frame): people: player bodies 0.34, cr: body parts 0.24, ...`, and `frameSections` in the JSON). The render
side has marks in the construct renderer (`cr: ...`: culling, body parts, merged chunks, parts drawn one by one, the flush,
the sweep with links, tracks and routes), the Sandbox draw (`sb: ...`) and the people (`people: ...`); the tick side the
same marks as `--trace-ticks`. Like that one it slows the frame. Each spot's `world` also records the construct renderer's
last frame: boxes, merged chunks drawn, parts drawn one by one, bodies culled and bodies drawn far.

## Noise: run alone

Other game windows and builds on the same machine halve the numbers: two runs of the same build, one with two other
game windows open, measured 648 and 286 fps at the colony overview. Every spot records how many cores' worth of CPU other
`CallOfSlop`, `dotnet`, `csc` and `MSBuild` processes used while it was measured (`otherCores`, `others`). The log line
says `NOT ALONE` and `--bench-compare` lists those spots: run again when the machine is free. Even alone, compare medians,
not means or 1% lows (one hitch moves those), and run the base and the change back to back, from separate build folders.

## A change's cost, step by step

1. Build the base (main, or your branch before the change) into its own folder:
   `dotnet build -c Release --no-restore -o ..\bench-base`. Build your change into another.
2. Run `--bench --out base.json` from the first and `--bench --out new.json` from the second, one after the other, nothing
   else running.
3. `--bench-compare base.json new.json`. Report the WORSE lines and the areas that moved. A change that costs frames
   needs the user's OK (frame rate comes first).

## What a run holds

Per spot: frames, `fps` (from the mean), `medianFps`, `low1Fps` (the slowest 1% of frames as fps), `frameMs` (mean, p50,
p95, p99, max), `gpuMs` (every GPU pass added up, per frame) and `gpuGapMs` (GPU time between the timed passes),
`draws`, `triangles`, `instances`, `allocBytesPerFrame` (main thread) and `allocAllThreadsPerFrame`, `gc` (collections
of each generation while measuring), `ticks` (server ticks per frame, mean and worst tick ms: the 8 ms budget),
`world` (constructs, players, parts), `cpu` (every F9 area with its mean and max ms per frame and its depth in the
tree; a parent includes its children), `gpu` (each pass's mean ms) and `worstFrames` (the three slowest frames, each
with the deepest areas that took over 0.1 ms in it: what made the spike). The run's head records the build, the GPU and
GL version, the window and the video settings (`video`): compare runs with the same settings.

## The F9 areas this reads

The benchmark records the F9 profiler (Source/Perf, docs in `Perf.cs`), so anything timed there shows up here. Sandbox's
own rows: *Sandbox tick* (under Match and mode) with *Constructs* (*Links, power, logic*, *Construct physics*,
*Machines, production*), *Spawns, pilots, debris*, *Colony, duties* and *Story*; *Space, travel* and *Terrain
streaming* under the server ticks; *Constructs (draw)* under Render, with GPU passes of the same names. To
time something new, add a `PerfArea` (and its name and parent in `Perf.cs`) and wrap the code in
`using (Perf.Measure(PerfArea.X))`: closed, a scope is one bool test. A GPU pass is a `PerfGpuPass` in draw order and
`Perf.Pass(area, pass)`.

The big construct rows have finer children (2026-11-27, Sean's works recording): *Extruders, presses* splits into the
Extruders and the Presses, each with its body rebuilds (a cut or a hand-off leaves the 5,000-part body to rebuild, and the
next machine to look pays for it); *Conveyors* into body rebuilds, Roller runs synced, riders moved and Routers;
*Spawns, pilots, debris* into each of its calls, the flush and its changed bodies sent; *Sun shadows* into the pick, caster
lists made, the still map redrawn and the moving bodies; *Bodies: cull, chunks, parts* into flames, designs and far detail,
merged plans, merged chunks (with chunk meshes built and waiting chunks), walked parts, machine work, idle meshes, unmerged
bodies and panels; *Links, tracks, legs, ropes, panels* into each kind of link. What a parent has left over its children is
its own work (the snapshot's "self" column): for *Bodies*, the per-body cull. The window's top line, its overlay, the
snapshot and the recording also say what limits the frame (`PerfLimit.cs`): CPU (the frame less the Swap and limiter waits)
against GPU (the timed passes), within a tenth "CPU and GPU", or VSync or the Max FPS cap when both finish early.

## Spots files

`tools/bench/factory.json` (`--bench factory`) measures one big build rather than a world: its `"blueprint"` (the Zero Day
Works) is spawned in front of the player on the Proving Ground in creative, and its spots view `body big` (the body with the
most parts). Each spot's `world` also records the shadow passes' boxes (`sunBoxes`, `roomBoxes`, `lampBoxes`) and the caster
cells they skipped (`casterCellsSkipped`).

`tools/bench/fleet.json` (`--bench fleet`) sets down 16 New Horizon ship designs standing still in rows (its `"setup"`: the
window tool's `designrow N SPACING NAME`, host and creative only) and views them close and from over the fleet: the frame cost
of many still ships. First numbers (2026-11-28, Sean's PC): CPU render 1.46 / 2.38 ms with the GPU at 0.36 / 0.58 ms, the
design meshes 1.3 ms of it drawn one by one; with every design body's solid meshes queued into one depth pass and one lit pass
(`Renderer.QueueDesign`, `FlushDesigns`) and their hidden design elements skipped part by part (`ConstructRender.NoLook`),
render 0.8 / 0.9-1.1 ms and median fps 619 / 425 to 843-1031 / 862-891.

`tools/bench/litship.json` (`--bench litship [--design FILE]`) boards a ship design (`"design"`, the Horizon Freighter, the
biggest shipped design, with 19 lamp-lit rooms on two decks; until 2026-12-02 it named the deleted Zero Day design and failed
at start-up). Its spots are `"do"` actions in place of a `"view"`: the window tool's `local X,Y,Z LX,LY,LZ` in the design's
body frame (`--design-check NAME --air` prints each room's floor). The setup opens the deck 1 chain of doors and two on
deck 2; the spots look down that chain both ways (`aboard_aft`, `aboard_fore`), into a lit room (`aboard_room`), down the deck
2 corridor (`aboard_deck2`), at the hull from outside by day (`outside_day`), and walk the deck 1 corridor while measuring
(`aboard_walk`): the dynamic lights' cost (the clusters, docs/render/OPENGL46.md) and the dark-interior maps', whose near
ring re-centres every metre walked. Each spot also records `lampsLit`, `lampsNear` and `lightsSent`.

**Moving spots.** A spot may have both a `"view"` and a `"do"`: the view first, then the actions. `"do": "hold MoveForward 5"`
with a short `"settle"` moves the eye while the spot measures (`aboard_walk`, and `works_walk` in `factory.json`, which flies
into the works' bays). The held key outlasts the spot, so a moving spot goes last in its file. Run it with Baked ship lighting on and off (`baked_ship_light=False` in the `--save-dir`'s
settings) and with `--no-light-clusters` for the before.

**Lit ship baseline (2026-12-02, Sean's PC, RTX 5090, commit f199e8e, 1600x900, calm).** Median fps / CPU render ms / GPU ms,
with dark interiors on and with `--no-dark-interiors`:

| Spot | Dark interiors on | `--no-dark-interiors` |
| --- | --- | --- |
| aboard_aft | 1117 / 1.70 / 0.52 | 1046 / 1.39 / 0.42 |
| aboard_fore | 1216 / 1.18 / 0.72 | 1177 / 1.40 / 0.45 |
| aboard_room | 1018 / 1.64 / 0.41 | 1113 / 1.28 / 0.47 |
| aboard_deck2 | 1053 / 1.56 / 0.46 | 1025 / 1.31 / 0.47 |
| outside_day | 1328 / 1.14 / 0.35 | 1249 / 1.26 / 0.48 |
| aboard_walk | 1038 / 1.53 / 0.55 | 1020 / 1.30 / 0.58 |

32-34 lamps lit and sent at every spot; `roomFarDrawn` climbs from 236 to 292 over the run. At about 1,000 fps the medians
are within noise: dark interiors add 0.2-0.36 ms of CPU render at four of the five spots aboard, and none at aboard_fore.
The spots are spiky either way: the median frame is about 0.9 ms but the 99th is 12-15 ms (1% low 60-95 fps), and the dark
interiors do not cause it. The works in the same build (`--bench factory`): works_outside 246 fps (render 3.26 ms, GPU
4.32), works_over 292 (2.98, 1.72), works_inside 206 (3.48, 5.44; 53,185 room boxes), works_walk 172 (3.63, 5.94;
`roomFarDrawn` 119 to 159 over the walk): flying through the bays costs about 0.15 ms of CPU and 0.5 ms of GPU over
standing in them.

`tools/bench/*.json`: `map`, `survival`, `calm`, `start` (a story start), `size`, `settle`, `frames`, `setup` (window-tool
actions run once before the spots), and `spots`, each a
`name` and a `view` in the window tool's tour form `TARGET | DIST,UP,BEARING` (Program.WindowShotTour.cs: `geo LAT,LON`,
`body N` or `X,Y,Z`; the eye DIST m out on a compass bearing
and UP m above, looking at it), with an optional `settle` and `frames` of its own. Keep names stable, because compare
matches spots by name; add a spot rather than move one. The play-test tour (`tools/playtest/tour.ps1`) uses the same
`perf` action, so its spots print `[bench]` lines too.

**Older baselines are not comparable (2026-11-17).** The penal colony, its outposts and the spaceport were removed, and
with them nine of the ten spots (colony_overview, colony_eye, muster_board, boiler_smoke, barracks, quarry_gangs,
outpost1_checkpoint, spaceport, spaceport_pad). Only `spine_ridge` is left, and the world round it no longer has the colony
in it, so take a new baseline before comparing; the numbers below are history.

## First numbers (2026-11-13, 4070 Ti, 1600x900, calm; other threads' game windows may have been open)

The colony spots run at 650-800 fps, the open ground at about 1,200. The GPU is busy only 0.2-0.45 ms a frame: the frame
is CPU-bound, and most of it is the render pass's CPU side (0.6-1.1 ms), chiefly *Constructs (draw)* (0.3-0.47 ms) and
*Players* (0.25-0.31 ms for 6-8 people). Spikes seen: a 4.7 ms Buildings frame at the colony overview, a 2.1 ms HUD
windows frame at the muster square and a 1.8 ms Machines, production tick at the first outpost. The cold storm costs
10-30% at the colony.
