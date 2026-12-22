# Mobile Performance Investigation Handoff

Use this as the task prompt for the next coding agent or as an investigation checklist.

## Goal and constraints

On-device use has been reported to consume too much RAM and CPU. Investigate the actual Unity Profiler evidence before changing code. Identify and measure the causes, then propose small, modular fixes for the highest-impact verified bottleneck. Do not do a speculative rewrite or make performance claims without a repeatable before/after measurement.

Preserve all existing user changes. In particular, do not overwrite or revert the current edits to `Assets/Characters/Animations/TestvisMovement.controller` or `Assets/Scenes/SampleScene.unity`, and do not alter the supplied profiler CSV. Do not commit or push.

## Project context

- Unity version: **2022.3.62f3**.
- The project streams OSM-backed terrain, roads, and vegetation in chunks. Relevant runtime code includes `Assets/Reader/WorldStreamer.cs`, `Assets/Reader/Terrain/LandChunk.cs`, `Assets/Reader/Road/RoadChunk.cs`, and `Assets/Reader/StreamingAssetsReader.cs`.
- The package manifest includes URP 14.0.12 and Unity Performance Profile Analyzer 1.2.4.
- The project `ReadMe` says OSM input is split into chunks to avoid loading large OSM files into RAM. That is design context, not proof of the current RAM issue's cause.

## Supplied profiler data

`Tools/markerTable.csv` is a semicolon-delimited Unity marker-table export: 637 marker rows covering 299 frames (frame indices 3986–4284). It does not identify the device, OS, build type, scene, resolution, capture mode, or time unit. The values below are copied as exported; confirm the time unit in the original Profiler/Analyzer UI before interpreting them.

| Marker | Median | Mean | Max | Coverage / count |
|---|---:|---:|---:|---|
| `PlayerLoop` | 28.35685 | 35.49477 | 136.7083 | 299 frames |
| `PostLateUpdate.FinishFrameRendering` | 12.98808 | 16.86254 | 105.5265 | 299 frames |
| URP `DoRenderLoop_Internal` | 10.86346 | 13.56291 | 57.95385 | 299 frames |
| `GameObject.AddComponent` | 26.01668 | 26.74553 | 27.47442 | 2 frames; 1,280 total calls |
| `Mesh.Bake PhysX CollisionData` | 9.924231 | 11.37615 | 12.82807 | 2 frames; 320 total calls |
| `GC.Alloc` | 0.04884899 | 0.0806205 | 2.430081 | 299 frames; Count Total 30,509 |
| `GC.Collect` | 5.679769 | 5.679769 | 5.679769 | 1 frame |

These are marker timings, not additive frame costs: parent/child rendering markers overlap. The `GC.Alloc` row gives no allocation-byte total. Memory counter rows including `Total Used Memory`, `App Resident Memory`, `GC Used Memory`, `GC Allocated In Frame`, `Texture Memory`, and `Mesh Memory` contain zero values. Treat RAM and allocated bytes as **unmeasured**, not as zero.

## Evidence-led investigation priorities

These are hypotheses to test, not confirmed causes:

1. **Recurring render-path CPU work:** URP/render markers appear in all 299 captured frames, with `FinishFrameRendering` at median 12.98808 (raw exported units). Inspect representative CPU Timeline frames and capture GPU Usage as well. Compare the same camera path at the same device resolution and quality settings; CPU render markers alone do not prove a GPU bottleneck.
2. **Intermittent chunk/component and collider work:** `GameObject.AddComponent` and `Mesh.Bake PhysX CollisionData` occur in only two frames, so investigate them as possible streaming spikes rather than a steady-state cost. `LandChunk` creates mesh components and assigns a collider mesh when a chunk comes within range; `RoadChunk.ApplyRoads` creates road objects with `MeshCollider`s. Correlate the spike frame indices with chunk loads, collider activation, and scene/startup events before changing either path.
3. **RAM and GC allocation bytes:** the supplied export cannot answer the reported RAM question. Capture actual memory counters/snapshots and bytes allocated per frame; then inspect retained meshes, textures, caches, and object lifetimes only if the capture points there.

Do not sum nested markers or infer causality from marker names alone. Keep cold-start/loading spikes separate from steady-state movement and compare the same phase across runs.

## Required reproduction and captures

Before optimization, record:

- Device model, OS version, available memory, Unity build target, build type (Development/Release), graphics API, and whether the Profiler was attached.
- App/build revision, scene, starting location/camera, route or movement scenario, resolution/render scale, quality level, target frame rate, and capture duration.
- Whether Deep Profile, script call stacks, or other instrumentation was enabled; these can alter runtime cost. Prefer a representative device capture with intrusive instrumentation off, then use targeted follow-up captures if needed.

Capture a repeatable run on the affected device:

1. In Unity 2022.3.62f3, connect the Editor Profiler to the running player (`Window > Analysis > Profiler`). Record separate captures for startup/chunk loading and warmed-up steady-state movement.
2. Enable **CPU Usage > Timeline** and retain the full Profiler data file, not just a marker summary. Include the frame range around the reported stalls. Use Profile Analyzer to select the same frame ranges and export its marker table CSV when a tabular comparison is useful.
3. Capture **Memory** module counters over the same phases, plus Memory Profiler snapshots if available in the project/tooling. Include app/device resident or committed memory, Unity total/used/reserved memory, GC used/reserved memory, and texture/mesh/graphics memory where the device exposes them.
4. Record **GC Allocated In Frame** in bytes and allocation call stacks/markers for the same frames. Include the `GC.Collect` frames and the frames with high `GC.Alloc`; the current CSV has counts/timing only, not bytes.
5. Keep the raw `.data` capture, exported CSV, memory snapshots, and device/build notes together. Do not trim or replace the supplied `Tools/markerTable.csv`; label each capture so startup and steady state cannot be confused.

## Change and validation bar

- First reproduce and map a measured cost to the responsible code path. If the present capture cannot establish that link, collect the missing data before editing.
- Propose one small change at a time, explain its expected trade-off, and preserve existing behavior and user edits.
- Re-run the same device, build configuration, scene, route, warm-up, and capture duration before and after each change. Compare median and tail frame times, memory counters/snapshots, GC bytes, and visual/gameplay behavior.
- Run the relevant existing tests and verify the result on the affected mobile device. Report exact capture conditions, measured before/after values, regressions, and anything still unverified; do not claim improvement based on editor-only results.
