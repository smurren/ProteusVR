# Building ProteusVR from source

This guide is for Windows users who want to compile ProteusVR themselves. You do not need to modify the original game or install a separate mod manager.

If you only want to play, use the precompiled Windows ZIP from the [Releases page](https://github.com/smurren/ProteusVR/releases) and follow the [player instructions](../README.md).

## 1. Install the prerequisites

| Requirement | Purpose |
| --- | --- |
| 64-bit Windows 11 | Supported Windows environment |
| Git | Download the source and the pinned Harmony revision |
| Windows PowerShell and `curl.exe` | Run the build and dependency scripts |
| .NET Framework 4.8 or 4.8.1 | Compile and run the 32-bit game host |
| Proteus installed through Steam (build `26897856`) | Supply the original game and local assembly references |
| SteamVR, a compatible headset and keyboard/mouse, a gamepad or motion controllers | Play and test the mod in VR |

The ProteusVR build uses the Windows x86 .NET Framework C# compiler. Check that it is present:

```powershell
Test-Path "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
```

The result should be `True`. The separate .NET SDK used to compile Harmony is obtained in step 3; it is not a replacement for the installed .NET Framework.

## 2. Get the source

Open Windows PowerShell in a writable folder outside Steam and Program Files:

```powershell
git clone https://github.com/smurren/ProteusVR.git
Set-Location ProteusVR
```

To reproduce a published version, use its matching release tag and the build guide from that revision. The examples below use `1.1.1`.

Run the remaining commands from the root of this checkout unless stated otherwise. Keep all downloaded dependencies, copied game files, compiled binaries and logs under `local/`. This directory is ignored by Git.

## 3. Prepare the dependencies

These steps are needed on a fresh checkout, not every time you edit the mod. Use the pinned inputs rather than substituting newer dependency versions.

### Harmony

Follow the [Harmony build instructions](harmony.md#local-source-build) in order. They cover downloading and verifying the pinned .NET SDK, cloning Harmony 2.4.3, restoring its locked packages, compiling the merged DLL and running a smoke test.

The resulting DLL must be at:

```text
local/deps/Harmony/Lib.Harmony/bin/Release/net48/0Harmony.dll
```

Keep the restored NuGet packages in `local/deps/packages/`. The release packager uses those archives to verify the dependency hashes and collect the required notices.

### OpenVR

Download and verify the pinned Valve OpenVR SDK files:

```powershell
.\build-openvr.ps1 -Acquire -VerifyOnly
```

This prepares `local/deps/openvr/`, including the matching C# binding, Windows x86 loader, signature file and license. It does not launch SteamVR. See [OpenVR setup](openvr.md) for the exact pins and offline verification command.

## 4. Choose how you want to build

Both workflows use the dependencies prepared above and your own installed copy of Proteus.

| Goal | Follow |
| --- | --- |
| Compile the mod and play with the same defaults as the downloadable release | [Build and play](#build-and-play) |
| Edit code, rebuild frequently and run development tests | [Develop and test](#develop-and-test) |

### Build and play

This workflow builds a portable ZIP just like the public release. It requires a clean, committed Git checkout. If you are experimenting with uncommitted changes, use the development workflow below instead.

1. In Steam, select **Proteus → Manage → Browse local files**. Note the full path of that folder. Use a supported, unmodified installation; the packager verifies the original game files by hash.
2. Return to the PowerShell window in the ProteusVR checkout and run:

```powershell
$stock = (Resolve-Path -LiteralPath (Read-Host 'Full path to the Steam Proteus installation')).Path
$zip = .\tools\Package-Release.ps1 -Version 1.1.1 -GameDirectory $stock
```

The script compiles ProteusVR, verifies the pinned inputs and creates `ProteusVR-1.1.1-windows.zip` under `local/release/`. It returns the ZIP's full path in `$zip` and writes a SHA-256 checksum and a build record beside it. The original Steam installation is used only as a source of game references and verification data.

3. Extract the generated ZIP into a new folder. For example, use the following commands in the same PowerShell session:

```powershell
$dest = Join-Path (Get-Location).Path 'local\play\ProteusVR-1.1.1'
if (Test-Path -LiteralPath $dest) { throw 'Choose a new extraction folder.' }
Expand-Archive -LiteralPath $zip -DestinationPath $dest -ErrorAction Stop
```

4. Start SteamVR and wait until it recognizes your headset. Then launch the extracted executable:

```powershell
Start-Process -FilePath (Join-Path $dest 'ProteusVR.exe') -WorkingDirectory $dest
```

The launcher finds your Steam installation, verifies it and prepares a private `Game` directory on first run. Allow approximately 110 MiB for the game copy. Subsequent launches can reuse it. You should see the Proteus title in your headset and be able to enter an island using your gamepad.

This uses the release profile: the headset title, SteamVR's recommended eye dimensions (application scale `1.0`), Adaptive canopy orientation and four-sample sharp vegetation rendering where supported. Automatic graphics fallbacks remain available. No extra launch arguments are needed.

To rebuild the portable release after source changes, commit the intended source and run the packaging command again. Extract the new ZIP into a fresh folder. For distribution and release qualification, follow the [release guide](release.md).

### Develop and test

Use this workflow for local code changes without packaging a release each time. It deploys into an isolated copy of the game and never modifies the original installation.

#### Prepare the test copy

In Steam, use **Proteus → Manage → Browse local files** to locate the original installation. From the ProteusVR root, copy it to the development test location:

```powershell
$stock = (Resolve-Path -LiteralPath (Read-Host 'Full path to the Steam Proteus installation')).Path
$testGame = Join-Path (Get-Location).Path 'local\test\Proteus'
if (Test-Path -LiteralPath $testGame) { throw 'Move the existing test copy aside first.' }
robocopy $stock $testGame /E /XJ /NFL /NDL /NJH /NJS /NP
if ($LASTEXITCODE -ge 8) { throw "Copy failed ($LASTEXITCODE)." }
```

This is a one-time setup. Reuse the test copy for subsequent builds. Do not commit or redistribute it. Flat and VR launches can still share the normal `Documents\Proteus` settings and postcards.

#### Build and deploy

With Harmony and OpenVR prepared, run:

```powershell
.\tools\Deploy-VrLaa.ps1
```

This builds and deploys the development launcher with Large Address Aware support into `local/test/Proteus/`. LAA is important for the game's 32-bit address space when rendering large stereo targets.

#### Launch the development build

Start SteamVR before launching VR. From the repository root:

```powershell
$testGame = (Resolve-Path -LiteralPath '.\local\test\Proteus').Path
Push-Location $testGame
try {
    & .\ProteusVR.exe --vr --vr-scale=1.0
}
finally { Pop-Location }
```

The development launcher starts in flat mode unless `--vr` is supplied. In VR it opens at the headset title, defaults to half of SteamVR's recommended eye dimensions, and leaves multisampling off unless requested. The explicit scale in this example requests the full recommended dimensions. Use **Build and play** to check the complete portable release profile.

To iterate on source changes, quit the game, run `Deploy-VrLaa.ps1` again from the repository root, and relaunch. Dependency preparation and copying the original game need not be repeated unless those inputs change.

#### Diagnose a gamepad

Use an isolated copy of the supported game. With the game closed and only the test controller connected, check both sticks and a button in Windows' `joy.cpl` test panel. Close the panel, then run the probe from the repository root.

```powershell
.\tools\Test-Controller.ps1 -GameDirectory .\local\test\Proteus -Seconds 45
```

Start with the sticks centered. Move each stick separately, including partial travel, then press the face, menu, D-pad and stick buttons one at a time. The console reports the SDL device name, GUID, raw inputs, mapping and Wuwei slot. Compare the raw lines with `Player One`, the state stock Proteus samples before its gameplay and VR focus handling. Keep the device summary and representative input lines for the report.

The probe builds locally against the verified x86 SDL and Wuwei binaries. It copies the game's `MonoGameJoystick.cfg` into an ignored probe folder if present. Otherwise Wuwei generates its defaults there. To investigate possible translation, repeat with `-DirectInputOnly` to disable SDL's XInput path for that probe process. A translated device can still appear through another path, so compare the device list, GUIDs and mappings. To try a measured SDL 2.0.1 mapping, pass one GUID-based row using `-Mapping`. The override applies to the probe session.

##### Compare Bluetooth and USB input

The tested DualShock 4 (`4c05cc09000000000000504944564944`) and DualSense (`4c05e60c000000000000504944564944`) each reported the same SDL GUID and required input bindings over USB and Bluetooth. The catalog has one row per GUID.

Native VR testing on the production-equivalent portable build passed for PS4 (DualShock 4) and PS5 (DualSense) controllers over USB and Bluetooth and for Xbox Elite Series 2. The maintainer verified title and island gameplay, recentering, reconnects, multiple-controller handling, focus recovery, clean exit, and production visual quality and performance. SteamVR handles dashboard navigation separately through its own controller support and bindings. [VR controller guide](motion-input.md)

The maintainer also verified the original flat-mode game launched through Steam with keyboard and mouse and an Xbox Elite Series 2.

With the game closed, disconnect the USB cable and connect only the Bluetooth controller under test. Run one capture per controller. Use `dualshock4` or `dualsense` for `$model` and substitute your isolated game folder if needed.

```powershell
$model = 'dualshock4'
$capture = ".\local\$model-bt-$(Get-Date -Format yyyyMMdd-HHmmss).txt"
.\tools\Test-Controller.ps1 -GameDirectory .\local\test\Proteus -UseCatalog -Seconds 75 2>&1 | Tee-Object -FilePath $capture
```

Start at rest. Move left stick up and right separately, then right stick up and right. Sweep L2 and R2 separately. Press and release Cross, Circle, Square, Triangle, L1, R1, Share or Create, Options, L3, R3, then D-pad up, right, down and left. Pause at neutral between controls. Label any deviations from this order in the report.

Record the device name, exact GUID, axis/button/hat counts, and resolved SDL bindings when present. `Raw` shows the underlying inputs even when SDL recognizes a catalog row, and `Player One` shows the corresponding Wuwei state. Compare raw indices and ranges with the USB capture before reusing bindings. If Bluetooth presents a different GUID or layout, derive a row from those measured inputs and try it with `-UseCatalog -Mapping $row`. In that follow-up, capture neutral, changed or ambiguous controls, and any affected trigger or button interaction. Keep captures under `local/`.

##### Use a custom mapping with the portable launcher

From your extracted portable folder, put verified SDL 2.0.1 mapping rows in a text file, one `GUID,name,bindings` row per line. Use the exact GUID and raw indices shown by the probe. A community database row is a starting point when the GUID matches. Confirm its bindings with the bundled probe because newer SDL databases may use different GUIDs, metadata, or syntax.

```powershell
$rows = Get-Content -LiteralPath .\controller-mappings.txt -ErrorAction Stop
$previousMapping = $env:SDL_GAMECONTROLLERCONFIG
try {
    $env:SDL_GAMECONTROLLERCONFIG = $rows -join "`n"
    & .\ProteusVR.exe
}
finally { $env:SDL_GAMECONTROLLERCONFIG = $previousMapping }
```

The launcher passes these rows to SDL after the built-in catalog, so valid later rows for the same GUID take precedence. SDL parses the rows. A row it rejects leaves the existing mapping available, while a syntactically accepted row can still bind the wrong inputs. Use `-UseCatalog -Mapping $row` to check recognition, the effective row, and the resulting inputs before gameplay. This procedure uses the launch environment and works with the precompiled portable build.

## 5. Optional regression tests

The following tests are useful when making code changes. They are not required merely to play a locally built package. Prepare the dependencies and isolated test copy first, and run the scripts serially because they share build output.

```powershell
.\tests\harmony-smoke.ps1 -HarmonyPath .\local\deps\Harmony\Lib.Harmony\bin\Release\net48\0Harmony.dll
.\tests\smoke.ps1 -LargeAddressAware
.\tests\audio-smoke.ps1 -LargeAddressAware
.\tests\controller-mappings.ps1
.\tests\motion-bindings.ps1
.\tests\vr-smoke.ps1 -LargeAddressAware -FullSizeGl -MultisampleGl
```

| Test | What it checks |
| --- | --- |
| Harmony smoke | 32-bit managed patch, invocation and unpatch |
| Bootstrap smoke | Launcher, arguments, LAA, mute and synthetic render hook |
| Audio smoke | Stock SDL mixer behavior using silent disk and dummy drivers |
| Controller mappings | Bundled x86 SDL registration, user override precedence and stock mapping behavior |
| Motion bindings | Action names, requirements, localization, source modes, output types and complete gameplay coverage for each default |
| VR smoke | Tracking, input, environmental interactions, lifecycle, full-size stereo targets, multisampling and fallbacks |

Add `-InstalledProfiles` to the motion bindings test to compare defaults with local SteamVR driver profiles, SteamVR Home and Sony's PC driver. This optional read-only check requires all those reference files. See [motion input](motion-input.md) for physical acceptance and driver differences.

The renderer tests require a working desktop OpenGL context and use a stand-in compositor. They are not a substitute for live headset testing. For changes to the portable ZIP, see the additional [release tests](release.md#release-verification).

## Troubleshooting

- **A build fails because a dependency is missing:** confirm the expected files under `local/deps/` and complete the corresponding [Harmony](harmony.md) or [OpenVR](openvr.md) instructions.
- **The original game fails verification:** use Steam's **Verify integrity of game files** feature and confirm the supported game build. Do not work around the hash checks for a release build.
- **The packager reports a dirty checkout:** use a clean committed revision, or use the development workflow for ongoing edits.
- **The game launches in flat mode:** the development executable requires `--vr`. The portable release starts in VR automatically.
- **VR startup or submission fails:** confirm that SteamVR recognizes the headset. The optional [OpenVR probe](openvr.md#standalone-probe) helps isolate runtime issues from game integration problems.

Keep diagnostic logs private until you have removed identifying paths or other personal information. See the [architecture overview](architecture.md) for the implementation and performance tools.
