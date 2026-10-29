# Performance baseline pass — VU1 / VU2 online scenes

Goal: get real numbers off a Quest 3 before changing any art or scene structure. Three
questions decide the optimization plan:

1. How much memory does `VU2ForestProtection` actually use with BG1/BG2/BG3 all resident?
2. How long does the scene take to load?
3. How expensive is the `ShowEnvironment` swap when the forest stage changes mid-game?

## What was added

| File | Purpose |
| --- | --- |
| `Assets/MyAssets/Script/Profiling/PerfProbe.cs` | Samples memory + render counters once a second, logs frame spikes over 20 ms, records one-shot timings. Writes `perf.csv`. Creates itself automatically — no scene changes. |
| `Assets/MyAssets/Script/TitleSceneManager.cs` | Times the async scene load, reports `SceneLoad.<sceneName>`. |
| `Assets/MyAssets/Script/VU2/VU2Controller/VU2EnvironmentController.cs` | Times the stage swap, reports `BG.HideAll`, `BG.SetActive.StageN`, `BG.ShowEnvironment.StageN`. |
| `Packages/manifest.json` | Added `com.unity.memoryprofiler` 1.1.0 (editor-only package). |
| `ProjectSettings/ProjectSettings.asset` | `enableFrameTimingStats` 0 → 1, so the driver reports real CPU/GPU frame cost. |

`PerfProbe` only bootstraps itself in the editor and in development builds, so a release
build is unaffected.

## Build settings for the profiling build

In **File ▸ Build Settings**, Android platform:

- Development Build — on
- Autoconnect Profiler — on
- Deep Profiling — **off** (it distorts every number; only switch it on for a targeted
  second pass on one suspicious method)

Leave everything else as the project ships it. Do not profile an editor Play Mode session
and call it a baseline — editor overhead and PC GPU make the numbers meaningless for Quest.

## Running the pass

Put the headset on and do a full normal run of each scene, online mode:

1. `VU1SeedCollection` — play a full round, collect seeds, let the timer run out.
2. `VU2ForestProtection` — play long enough to cross **both** score thresholds in
   `VU2OfflineVersionLogic.cs:91` (150 and 240) so stages 1 → 2 → 3 all fire. Then lose
   score if you can, so a downgrade swap fires too.

While playing, watch for a visible hitch at the moment the forest changes. If you feel it,
it will be in the CSV as a `spike` row next to a `BG.*` mark.

## Collecting the results

The CSV lands in the app's persistent data path on the headset:

```bash
adb pull /sdcard/Android/data/com.eu.project_simple.nstda.BioDiVRestorerV2/files/perf.csv
```

The console lines also show up in logcat if you prefer that:

```bash
adb logcat -s Unity | grep PerfProbe
```

### CSV columns

`time, scene, type, label, ms, frameAvgMs, frameP95Ms, frameMaxMs, cpuMs, gpuMs, reservedMB, usedMB, gcMB, textureMB, meshMB, drawCalls, setPass, batches, triangles`

- `type` is `sample` (once a second), `mark` (a one-shot timing), `spike` (a frame over
  20 ms) or `scene` (a scene finished loading).
- `cpuMs` / `gpuMs` come from the driver. `-1` means the platform reported nothing — check
  that Frame Timing Stats survived the Player Settings round trip.
- Render counters (`drawCalls`, `batches`, `triangles`) are only populated in a development
  build.

## Also worth capturing

**OVR Metrics Tool** (sideload from Meta, enable persistent overlay) gives app FPS, stale
frames, and GPU/CPU utilisation level straight on the display. One screenshot per scene is
enough and it cross-checks the CSV.

**Memory Profiler snapshot** — with the headset connected and the Profiler attached, open
*Window ▸ Analysis ▸ Memory Profiler*, select the device, capture a snapshot while standing
in VU2 at stage 2. The tree map breaks memory down by texture and mesh, which is what
decides whether BG1/BG3 have to be streamed at all.

## Targets to compare against

Quest 3 at 90 Hz gives an 11.1 ms budget per frame, both eyes.

| Metric | Target | Why |
| --- | --- | --- |
| GPU frame time | < 10 ms | leaves headroom for reprojection |
| CPU frame time | < 8 ms | main thread must not be the limit |
| Draw calls | < 200 | measured 942 in VU1, ~1800 active in VU2 |
| Triangles | < 350k | VU1 currently estimated 1.0–1.5M |
| Scene load | < 8 s | currently unknown, 11003 objects in VU2 |
| `BG.ShowEnvironment` | < 2 ms | anything over ~11 ms is a dropped frame the player feels |
| Total used memory | < 2.5 GB | Quest 3 app budget; three resident environments is the risk |

## Filling in

| Metric | VU1 online | VU2 online |
| --- | --- | --- |
| GPU ms (p95) | | |
| CPU ms (p95) | | |
| Draw calls | | |
| Triangles | | |
| Scene load (s) | | |
| Texture memory (MB) | | |
| Mesh memory (MB) | | |
| Total used (MB) | | |
| `BG.SetActive` worst (ms) | n/a | |

## Reading the result

- **`BG.SetActive` over ~11 ms** → the swap itself is a bug worth fixing regardless of
  memory, and the fix is cheap (spread activation over frames, or keep the hierarchy active
  and move it out of the camera's range).
- **Total used memory comfortably under budget** → keep all three environments resident,
  skip additive scenes and Addressables entirely, spend the effort on textures and LODs.
- **Total used memory near or over budget** → the texture import pass comes first, then
  re-measure. Streaming is only worth its complexity if memory is still over after that.

## Reverting

The instrumentation is three small edits plus one new file. To take it out: delete
`Assets/MyAssets/Script/Profiling/`, revert the `PerfProbe.Mark` lines in
`TitleSceneManager.cs` and `VU2EnvironmentController.cs`. The Memory Profiler package and
Frame Timing Stats are harmless to leave in place.
