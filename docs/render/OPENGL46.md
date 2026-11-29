# OpenGL 4.6

The game needs an OpenGL 4.6 core context (Karl, 2026-11-29). Until then it fell back to 4.1 core (always on macOS,
or with `--gl41`), and every render feature newer than 4.1 kept a 4.1 branch. The fallback, `--gl41`, the Mac build
and its release job were removed together: macOS offers 4.1 at most, so there is no Mac version. What needs 4.6:
an NVIDIA or AMD GPU from 2012 on, Intel graphics from 2015 on (Skylake), or Mesa on Linux. Older Intel laptops
(Haswell, Broadwell: 4.3 / 4.4) can't run the game.

Everything here lives in `Source/Render/RenderCaps.cs`, `GlDebug.cs`, `GlCompute.cs`, `StreamRing.cs` and the window
code in `Source/App/Program.cs` (`CreateWindow`).

## The context

`Program.CreateWindow` asks GLFW for 4.6 core (forward-compatible; a debug context in dev builds, not in release
builds and not in `--gl-bench`). If the driver can't make one, or `RenderCaps.Detect` finds a missing entry point
(KHR_debug, buffer storage, multi-draw indirect, compute, DSA, clip control) or fewer than two storage blocks in a
vertex shader, the game stops with a message that names what is missing and asks for a driver update (the crash
box on Windows, `callofslop.log` everywhere). Otherwise it logs one line, for example:

    [gl] OpenGL 4.6 (4.6 (Core Profile) Mesa 25.2.8; llvmpipe (LLVM 20.1.2, 256 bits)), anisotropy 16x, reversed float depth; experiments: persistent off

`RenderCaps.Ready` is true once that context is checked; it is false headless, where nothing may touch GL. There are
no feature flags: code uses compute, storage buffers and the rest directly.

## Shaders

Every shader source starts with `#version 460 core` on its own line and goes through `RenderCaps.Glsl` before
`SetSource`, which puts the prelude in its place (the same version line, then `#define REVZ 1` or `0`: reversed
depth, docs/render/DEPTH.md). A source without that first line throws, so a new shader can't skip the prelude. The
"GL 4.6" self-test section (`Source/App/SelfTestGl46.cs`) finds every shader source by reflection (70 of them),
checks each takes the prelude and has no `GL46` branch left, and checks the experiment flags; it runs headless.

## What is always on

- **KHR_debug output** (`GlDebug.Install`, dev builds): the driver reports errors, undefined behaviour and performance
  hints as they happen, synchronously, so a `[gl] error` log line carries the failing call's stack trace (the first
  five). Notifications are muted; each message id prints at most three times, 200 messages in all. `GlDebug.Error()`
  is what the renderers' set-up lines print: the `glGetError` flag or, failing that, the first error the callback caught.
- **Object labels** (`GlDebug.Label`): every renderer names its programs, vertex arrays and buffers, so debug messages
  and GPU capture tools say what a buffer is.
- **Multi-draw indirect for props** (`PropRenderer.QueueRun` / `FlushIndirect`): each visible run is a
  `DrawElementsIndirectCommand` and one `glMultiDrawElementsIndirect` draws a pass (90 draw calls became 3 on Ashgrave
  Cathedral, 34 became 1 on Horde Test).
- **GPU particles** (`Source/Render/Fx`, docs/render/MATERIALS.md "Effects"): a storage buffer pool stepped by compute
  shaders, births through a persistent `StreamRing`, one `glDrawArraysIndirect`. The CPU pool the 4.1 path used is gone.
- **The material table** (`SurfaceGpu`) is a storage buffer at binding 6.
- **Clustered lights** (`LightGrid.SendLights`, 2026-11-29): the frame's dynamic lights (up to 1,024; muzzle flashes,
  blasts, construct lamps) go into a storage buffer at binding 5, four vec4s a light, through a `StreamRing`. A compute
  pass (`LightGrid.BinSrc`) sorts them into 16 x 9 x 24 clusters of the world pass's view (depth slices by the log of
  the linear view depth, 0.5 to 200 m, the last running on), up to 128 lights a cluster in the order they were added
  (their rank), into a buffer at binding 7, then `glMemoryBarrier(GL_SHADER_STORAGE_BARRIER_BIT)`. A pixel finds its
  cluster with the camera the clusters were made for (`LitList` in `Lighting.Glsl`) and loops over that list alone; a
  pixel outside that view (a pass with its own camera), an orthographic view or no compute pass loop over the first 64.
  `ConstructLamps` still picks which lamps light (the rooms the eye sees first): up to `LampsLit` (128), the first 32
  shadowed (`LightGrid.MaxShadowed`, a `LampShadows` slot each) and the rest only while the eye sees them, since their
  light goes through walls. `--no-light-clusters` turns the clusters off (the before for a timing).
- **Base-instance merged draws** (`Renderer.MergedInstances`, 2026-11-29): a merged mesh's instance attributes point at
  slot 0 once and each shape group is drawn from its first slot with a base instance; a cube group is drawn indexed
  (36 indices into the cube's 24 different vertices). `--merged-repoint` draws as before (the attributes re-pointed per
  group, 36 vertices a cube).
- **`StreamRing` grows safely mid-frame**: the buffer it grew out of stays mapped for three frames, so a pointer handed
  out before the grow (or a worker still writing through one) stays good.
- **Reversed float depth** (`glClipControl`, docs/render/DEPTH.md), unless `--gl-no=revz`.
- **Conservative occlusion queries** for merged construct chunks (`GL_ANY_SAMPLES_PASSED_CONSERVATIVE`).
- **DSA** for `StreamRing`'s buffer (`glCreateBuffers` / `glNamedBufferStorage`).
- **GPU timer queries** (`Source/Render/GpuStampRing.cs`), used by F9 and the bench.

## Experiments

`--gl-on=NAME[,NAME]` / `--gl-no=NAME[,NAME]` flip an experiment for an A/B (`RenderCaps.Active`); the bench toggles
each one itself and compares the pictures. One is left:

| Name | What | Default | Why |
| --- | --- | --- | --- |
| `persistent` | The box batch's per-frame instance data (horde bodies, players, guns) and the mass horde's crowd instances, written straight into a persistently mapped, triple-buffered, fenced ring (`StreamRing`) and drawn with `glDrawArraysInstancedBaseInstance`, instead of `glBufferData` orphaning + `glBufferSubData` (`Renderer.FlushBatch`). | off | On llvmpipe it cost 1-2.5 ms of CPU a frame on Horde Test and showed nothing on Downtown. Worth an A/B on a real GPU with `--gl-on=persistent`. |

Not tried: bindless textures (not widely enough supported).

## Compute

`GlCompute.Create(source, label)` compiles a compute shader through the prelude (null with no context or when it
fails, logged), `BindStorage` binds an SSBO, `Dispatch` runs it and `Barrier` makes its writes visible to the next
vertex fetch, indirect command or read-back. `--gl-bench` runs `GlCompute.SelfCheck` first (a kernel that doubles 256
floats, read back: `[glbench] compute self-check: ok`). The particles use it. Where else it can go, now with no
fallback to keep: GPU culling that writes its own indirect commands (`glMultiDrawElementsIndirectCount`), skinning,
Clustered light lists use it (above), and so does the ship light bake's tracer (`ShipLightGpu.cs`: storage bindings
8-15, pumped once a frame from `Renderer.BeginFrame`; its sums are floats in a storage buffer, read back through a
persistently mapped buffer and packed into the RGB9E5 atlas by the worker, since RGB9E5 is not an image format).

## Measuring: `--gl-bench`

`CallOfSlop --gl-bench ["Map" ...] [--frames N] [--horde N] [--bench-size WxH] [--bench-shots]` (`Source/App/
Program.GlBench.cs`) opens the window, and for each map (Downtown, Ashgrave Cathedral and Horde Test unless named)
draws the map-select overview and two spawn views at a fixed clock, with a synthetic horde of N zombies in front of
the camera on Zombies maps. Each view is drawn with every experiment on, each one off in turn and all off, the
configurations taking turns frame by frame, and the log gets per configuration the median CPU time to submit the
frame, the median frame time with `glFinish`, the median GPU time, the prop draw calls and a per-pass CPU/GPU split.
It uses a throwaway save copy, no debug context and vsync off. `--bench-size 320x180` keeps the pixels cheap so
submission shows. The numbers measured in the agent container (llvmpipe, software GL) are CPU numbers and say nothing
about a real driver; draw-call counts and pictures are what they are good for. With constructs (`--bench-bp "Zero Day
Works"`) the configurations also take in "no base instance"; `--bench-gl46` runs only "all on", "no base instance" and
"no light clusters" (the plan's gates).

## Testing

- **Headless:** the "GL 4.6" self-test section (every push, CI Linux).
- **With a window, no GPU:** `MESA_GL_VERSION_OVERRIDE=4.6 MESA_GLSL_VERSION_OVERRIDE=460 xvfb-run -a -s "-screen 0
  1280x720x24" dotnet bin/Release/net10.0/CallOfSlop.dll --window-shot OUT.png` (or `--light-shots`, `--gl-bench`).
  Mesa llvmpipe offers 4.5 unless told 4.6, and runs every feature once it is (KHR_debug included). The cloud
  start-up hook (`.claude/hooks/cloud-start.sh`) sets both variables.
- **On a real GPU:** `--gl-bench`; `--bench-shots` to compare the pictures.
- CI does not open a window; the Linux and Windows self-tests cover the code that needs no context.
