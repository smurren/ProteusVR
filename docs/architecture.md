# ProteusVR architecture

This document explains how ProteusVR integrates with the original game and where to look when modifying the implementation. For instructions to compile and run the mod, start with the [build guide](build.md).

## Overview

ProteusVR runs the original Steam game inside a 32-bit .NET Framework process on 64-bit Windows. It uses Harmony to intercept selected game functions and OpenVR to communicate with SteamVR. The original game remains responsible for simulation, world generation, gameplay and audio.

| Original component | Responsibility |
| --- | --- |
| Proteus | Game state, world generation and gameplay |
| Wuwei | SDL window, input polling and frame loop |
| Tianxia | Camera and terrain rendering |
| Tao | OpenGL bindings used by the legacy renderer |

The game already contains an older stereoscopic drawing path. ProteusVR adapts its separation of simulation and rendering to modern headset tracking and stereo submission rather than replacing the game engine.

## Launcher and runtime patching

### Preparing the game

The portable launcher finds the supported Steam installation and verifies its 783 original files against the stock manifest. It creates a separate `Game` directory alongside the launcher, leaving the Steam installation untouched.

Preparation checks the mod payload and available disk space, uses a mutex to prevent concurrent setup, and verifies the staged copy before renaming it into place. A readiness marker allows a matching copy to be reused. Interrupted preparation can be recovered; an unrecognized `Game` directory is left in place for the user to move aside.

- [`src/PortableInstall.cs`](../src/PortableInstall.cs) — verification, copying, recovery and reuse.
- [`src/SteamLibraries.cs`](../src/SteamLibraries.cs) — Steam installation discovery.

The prepared child runs beside the original managed executable and game assets. The VR and desktop versions share the normal `Documents\Proteus` settings and postcards.

### Loading the game and extending its renderer

[`src/Bootstrap.cs`](../src/Bootstrap.cs) loads the adjacent original executable and invokes its managed entry point on an STA thread. [`vr/GameVr.cs`](../vr/GameVr.cs) installs Harmony hooks before the game begins. The original game files remain read-only.

The portable launcher is x86 **Large Address Aware (LAA)**. On 64-bit Windows, this allows a 32-bit process to address up to 4 GiB of virtual address space rather than the normal 2 GiB. High-resolution stereo buffers, multisampling and driver allocations can otherwise exhaust or fragment the available address space. Apply this flag to the mod host, not the original Steam executable. See the [LAA build tool](../tools/Copy-LargeAddressAware.ps1) and Microsoft's [Windows memory limits](https://learn.microsoft.com/en-us/windows/win32/memory/memory-limits-for-windows-releases).

## Stereo, tracking and lifecycle

### Rendering one frame

The stock frame loop remains responsible for updating the simulation. Both eyes must render the same simulation state.

```text
Stock simulation / input / audio
                |
        Shared headset pose
                |
       +--------+--------+
       |                 |
    Left eye          Right eye
    view + projection view + projection
    offscreen target  offscreen target
       |                 |
       +--------+--------+
                |
        SteamVR submission
                |
        Desktop presentation
```

Each eye has its own view, asymmetric projection, viewport and offscreen target. The shared headset pose comes from OpenVR. Game and OpenGL state are restored around rendering and submission; the desktop mirror is presented once.

Some stock drawing operations advance random-number state or modify camera and rendering caches. [`vr/RenderRandom.cs`](../vr/RenderRandom.cs) records and replays supported rendering randomness so the second eye does not advance simulation randomness. Preserve per-eye clipping, draw order, projection resets and state restoration when modifying hooks.

Main components: [`openvr/VrSession.cs`](../openvr/VrSession.cs) for runtime pose and projection data, and [`vr/GameVr.cs`](../vr/GameVr.cs) for game integration and stereo rendering.

### Head tracking and controller input

The VR camera combines body yaw, a recentered standing-space origin, tracked headset rotation and translation, and the eye offsets. Movement and conventional turning remain body-relative, with independent headset movement. Stock input and gameplay rules remain in place.

The shared bootstrap supplies verified device GUID mappings from [`src/ControllerMappings.cs`](../src/ControllerMappings.cs) before the game's SDL initialization. SDL reads the catalog and then any existing `SDL_GAMECONTROLLERCONFIG` rows, so user mappings take precedence. The catalog is compiled into the launcher. Other devices continue through SDL's built-in mappings and Wuwei's generic joystick path.

Island recentering establishes the current rendered head position and horizontal heading as the new reference. Keyboard F3, the separate gamepad and motion-controller hold detectors, and the rebindable SteamVR action converge on the island renderer's anchor update. At the VR title, F3 and the Sense chord share the existing panel placement operation. Sony's system recenter changes the runtime's standing origin. The app retains its island reference until an in-game recenter. Input is gated during menu transitions or loss of focus, with neutral input required before gameplay commands are rearmed.

See [`vr/GameTracking.cs`](../vr/GameTracking.cs) and [`vr/VrControls.cs`](../vr/VrControls.cs).

The integrated VR session registers [SteamVR actions](../input/actions.json) at startup. [MotionInput](../openvr/MotionInput.cs) produces one sample at the original Player One read. The two sources rearm independently and share stock gamepad semantics. See [motion controller integration](motion-input.md) for the input audit, driver evidence and acceptance procedure.

### Headset-directed environmental interactions

In v1.1.1, `GameVr.TrackWorldHead` retains the world-space forward and horizontal directions from the existing stereo head pose, including the tracking reference and current body yaw. The next simulation update uses these directions. The forward value marks validity and is cleared after the update, before acquiring the next render pose, on tracking-origin changes and on island exit. This reuses the existing OpenVR pose acquisition.

Targeted Harmony substitutions supply the appropriate direction to the six original calculations. See [GameVr](../vr/GameVr.cs).

| Interaction | Original method | Direction |
| --- | --- | --- |
| Sun glare and audio | `CelestialSphere.UpdateSunEffects` | Full 3D |
| Aurora audio | `Aurora.DoAudioCues` | Equivalent pitch |
| Meteor audio | `MeteorDispenser.Update` | Full 3D |
| Spirit guide audio | `GuideThing.CalcPlayerLookFactor` | Horizontal |
| Ghost dust and spirit vignette effects | `VignetteManager.GetLookAtVolume` | Horizontal |
| Tower teleportation | `PlayerObject.CheckTowerTeleport` | Horizontal and equivalent pitch |

Equivalent pitch inverts the stock camera's slope calculation and clamps to the original internal limits, including at vertical headset poses. The stock angular thresholds, distance requirements, environmental conditions, audio curves and simulation cadence are preserved. Body-relative movement, wildlife behavior, authored cameras and the original flat-game path continue to use stock state.

Audio and visual checks fall back to the stock direction when tracked orientation is unavailable. In active VR, `PlayerObject.DoTowerTeleport` is suspended during tracking or gameplay input interruptions to preserve the original travel latch. Existing recentering and stereo camera state restoration remain in place.

When the player looks directly toward or away from the sun, floating-point rounding can push the dot product of two normalized vectors just outside the valid range for `Acos`. `GameVr.SunAngle` clamps the input to [−1, 1] before the original glare and sound calculations.

### Scenery and weather visibility

The stock active area controls simulation. [TileVisibility](../vr/TileVisibility.cs) computes a separate set of visible tiles once per stereo pair using the tracked head position, horizontal heading and current draw distance. It retains the game's three-tile setback and widens the rear cutoff when either eye can see farther back. The stock draw loop and vegetation catalogue use the same selection. The renderer clears the mask reference after both eyes finish.

The game keeps its weather sprites in a moving square ahead of the character. For drawing, ProteusVR wraps cloud and rain positions into an equivalent square around the avatar and checks depth separately for each eye. Cloud size easing samples cover at the wrapped position. Wind, rainfall simulation, ground impacts and gameplay weather queries continue to use the original positions.

### Texture atlas sampling

In multisampled eye views, [GameVr](../vr/GameVr.cs) insets the top texture edge of tower walls and spirit statue heads to reduce bleeding from adjacent atlas cells. For the sun and moon, it insets all four edges of whichever of the four disc variants the game selects. Both eyes use a common margin based on disc size, eye target dimensions and projection scale. Stars and seasonal flames retain their original sampling.

### Title, menus and scene transitions

The headset title and menus reuse the stock user interface as a VR panel. Title, island generation, gameplay and return-to-title transitions manage panel placement, render-target allocation and compositor state.

The game can finish generation as soon as spring audio is ready. Loading a postcard immediately starts the saved season, so `GameVr.CheckPostcardAudioReady` keeps the title polling while the audio loader is alive and that season's audio manager is missing. An autumn postcard can start before winter audio finishes loading. New islands retain the original readiness check.

Graphics resources must be released before regeneration or context replacement. Tracking is then established for the next island. A startup deadline bounds a stalled OpenVR initialization.

See [`vr/MenuPanel.cs`](../vr/MenuPanel.cs) and [`vr/StartupDeadline.cs`](../vr/StartupDeadline.cs).

## Vegetation and capability fallbacks

### Preserving the game's visual style

The production renderer retains the stock vegetation atlas, animation and draw ordering. Adaptive canopy orientation preserves each foliage clump's pivot and close-range coverage, then gradually aligns the clumps toward a shared tree bearing at greater distances. This improves stereo appearance while reducing repeated orientation work.

The sharp vegetation path improves the stability of alpha-tested sprite edges without replacing the original art. Some seasonal leaves and blossom marks are instead painted into the ground texture. They still use nearest-filtered terrain sampling and may shimmer as the view moves. Improving those textures is a separate problem from stabilizing vegetation sprite coverage.

See [`vr/AdaptiveCanopy.cs`](../vr/AdaptiveCanopy.cs) and [`vr/VegetationSampling.cs`](../vr/VegetationSampling.cs).

### CPU rendering optimizations

| Technique | Purpose |
| --- | --- |
| Vegetation tile catalogue | Skip empty vegetation dispatch while preserving stock tile and object order |
| Packed tile batch replay | Reuse eligible first-eye geometry for the second eye, retaining its independent projection |
| Fast billboards | Reuse prepared billboard geometry inputs |
| Current body yaw | Align drawing with the latest simulation turn |

Mixed or invalidated data falls back to the existing rendering path. Preserve stock batch-capacity flushes as well as explicit flushes when changing or comparing ordered geometry.

See [`vr/VegetationTileCatalog.cs`](../vr/VegetationTileCatalog.cs), [`vr/PackedTileBatches.cs`](../vr/PackedTileBatches.cs) and [`vr/GameVr.cs`](../vr/GameVr.cs).

### Production defaults and graphics compatibility

The portable release starts at the headset title, uses SteamVR's recommended eye dimensions at application scale `1.0`, and requests four-sample eye targets. Relaunch after changing SteamVR resolution, because the recommendation is read during initialization.

| Available capability | Rendering path |
| --- | --- |
| Four-sample targets and compatible OpenGL 4.4 context with persistent coherent buffer storage | Sharp vegetation rendering with streamed geometry |
| Multisampled targets available, sharp path unavailable | Multisampled targets with stock vegetation sampling |
| Multisample allocation fails | Retry single-sample targets at the same eye dimensions |
| Streaming region is busy | Fall back to client-array submission |

These are capability-based fallbacks, not user-facing quality presets. The development launcher has different defaults; use the portable package to check the release profile.

See [`vr/MultisampleEyes.cs`](../vr/MultisampleEyes.cs) and [`vr/StreamingBatches.cs`](../vr/StreamingBatches.cs).

## Isolated test copy

Development builds and tests use a private copy of the supported game under `local/test/Proteus/`. Follow the [test-copy and development deployment instructions](build.md#develop-and-test). Do not write into the original Steam installation or distribute copied game assets.

## Regression tests

The [build guide's test section](build.md#5-optional-regression-tests) provides the commands for Harmony, bootstrap, audio and VR fixtures. The [release guide](release.md#release-verification) covers the packaged launcher and archive checks.

Renderer fixtures exercise full-size stereo targets and fallbacks with a stand-in compositor. Live headset testing separately validates runtime initialization, stereo presentation, pacing and comfort. Run tests serially because they share local build outputs.

## Developer diagnostics and performance

Use the [OpenVR probe](openvr.md#standalone-probe) to separate runtime startup or submission issues from the game hooks. For integrated diagnostics, use the isolated LAA development deployment described in the build guide.

[`tools/Measure-VrPerformance.ps1`](../tools/Measure-VrPerformance.ps1) launches a profiling-enabled development build and records binary hashes, requested and effective settings, and timing results under `local/`. With SteamVR running, press **Insert** during focused island gameplay to capture a 20-second window.

When comparing implementations:

- Match the island, viewpoint, route, eye dimensions and effective graphics path.
- Inspect active CPU execution, elapsed stage timings, GPU timings and compositor counters separately.
- Compare frame-time tails as well as averages. Pose waiting is not the same as active CPU workload.
- Keep stand-in fixture measurements distinct from live headset performance.

Automated launches should use `--mute` or an appropriate process-scoped silent SDL audio driver. Keep logs local and redact identifying paths or account details before sharing them.
