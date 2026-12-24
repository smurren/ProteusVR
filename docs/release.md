# Packaging a ProteusVR release

This guide is for preparing and verifying a distributable Windows ZIP. If you only want to compile the mod for personal use or develop it locally, start with the [build guide](build.md). Players can follow the [installation instructions](../README.md).

## Clean release build

### 1. Prepare the inputs

Follow the [build guide](build.md) to install prerequisites and prepare [Harmony](harmony.md#local-source-build) and [OpenVR](openvr.md#acquire-and-verify).

Before packaging:

- Use a clean, committed checkout with a tracked `LICENSE`.
- Keep the verified Harmony DLL and its restored `.nupkg` archives in the expected `local/deps/` layout. Packaging checks the pinned DLL and runtime package hashes.
- Use the supported original Steam installation of Proteus, build `26897856`. The packaging script checks the paths and SHA-256 hashes of all 783 stock files before building.
- Prepare the [isolated game copy](build.md#prepare-the-test-copy) if you will run the audio and VR regression fixtures. These tests need local game references even when testing the packaged renderer.

### 2. Build the ZIP

From the repository root in Windows PowerShell:

```powershell
$stock = Read-Host 'Full path to the supported Steam Proteus installation'
$zip = .\tools\Package-Release.ps1 -Version 1.1.1 -GameDirectory $stock
```

Pass the **original Steam game folder**. The packager reads it for references and hashes. Run the public build from the finalized, clean v1.1.1 source revision. The `-ForTesting` switch is reserved for private rehearsals and produces `ProteusVR-1.1.1-test-windows.zip`.

The packager compiles the mod, checks its dependencies and creates the release artifacts in a generated directory under `local/release/`:

| Artifact | Purpose |
| --- | --- |
| `ProteusVR-1.1.1-windows.zip` | Downloadable player package |
| `ProteusVR-1.1.1-windows.zip.sha256` | Detached SHA-256 checksum |
| `ProteusVR-1.1.1-windows.zip.build.json` | Release version, source revision, build inputs, compiler and dependency provenance |

Keep generated artifacts outside version control. The build record must identify the exact committed source revision used for the release.

## Release verification

### Automated tests

Complete the Harmony hash and smoke checks in the [Harmony guide](harmony.md#local-source-build). With the dependencies and isolated game copy prepared, run the following commands from the checkout root, in the same PowerShell session as the packaging command:

```powershell
$prepared = .\tests\portable-release.ps1 -Archive $zip -GameDirectory $stock
.\tests\motion-bindings.ps1
.\tests\controller-mappings.ps1
.\tests\vr-smoke.ps1 -LargeAddressAware -FullSizeGl -MultisampleGl -PreparedReleaseGame $prepared
.\tests\smoke.ps1 -LargeAddressAware
.\tests\audio-smoke.ps1 -LargeAddressAware
```

Run these serially. The portable test needs Windows to be able to discover the Steam installation passed in `$stock`. It checks archive integrity, preparation and reuse, recovery, removal, production defaults and original game integrity. The remaining fixtures check the 32-bit LAA bootstrap, silent audio, environmental interactions, rendering and graphics fallbacks. The VR fixture uses a stand-in compositor and requires a working desktop OpenGL context.

### Archive and provenance checklist

- [ ] The complete [portable payload](#portable-payload) is present, including the required licenses and notices.
- [ ] The stock file manifest and every internal payload checksum match.
- [ ] The detached ZIP checksum and build record agree with the actual archive:

  ```powershell
  Get-FileHash -LiteralPath $zip -Algorithm SHA256
  ```

- [ ] The build record identifies version `1.1.1`, the intended release commit, a clean checkout, and `privateTest: false`. Its source input hashes match that commit.
- [ ] The pinned Harmony and OpenVR inputs match, and the Valve loader retains its upstream Authenticode signature.
- [ ] The locally built binaries contain no machine-specific debug paths. The portable fixture includes a PE debug-directory check.
- [ ] No original game assets, private diagnostics or personal information are included in the archive or any build record intended for publication.
- [ ] The 783 original Steam file hashes remain unchanged.

### Headset check

Extract the release ZIP into a fresh writable directory, start SteamVR and launch `ProteusVR.exe` without arguments. Verify first-run preparation, title and gameplay presentation, audio, gamepad controls, recentering, visual quality and normal shutdown. Check that a subsequent launch can reuse the prepared game copy.

For v1.1.1, headset testing covered environmental interactions, scenery and weather visibility during independent head movement, celestial rendering and overall performance. Testers observed directional audio while aurora and meteor activity overlapped. The final headset session confirmed normal postcard creation, return to title, reload and teleportation at a naturally encountered tower.

Automated checks cover [individual environmental cues and tower behavior](../tests/EnvironmentalSmoke.cs), [tile visibility and sun-angle bounds](../tests/VrSmoke.cs), [cloud and rain rendering](../tests/CloudSmoke.cs) and [seasonal audio readiness](../tests/TitleLifecycleSmoke.cs). Automated game runs also loaded autumn postcards. The physical postcard check covered the normal save and reload sequence.

For v1.1.0, physical motion controller testing covered PS VR2 Sense. The eight additional controller families have default bindings and await physical testing. Keep live results distinct from automated fixture coverage. Minimum hardware requirements and broader SteamVR compatibility remain open. [Compatibility and known issues](../README.md#compatibility-and-known-issues) · [VR controller guide](motion-input.md)

### Publish

Use the [v1.1.1 release notes](../release/notes-v1.1.1.md) and point the `v1.1.1` tag at the exact source revision used to build the ZIP. Attach the Windows ZIP, detached SHA-256 file, and reviewed build record. GitHub supplies matching source archives from the tag. Check that the build record contains only relative source paths and public build metadata before uploading it.

## Portable payload

The v1.1.1 package contains 21 files. The packager uses an explicit file list, and the portable regression test checks the archive against that list.

| File | Purpose |
| --- | --- |
| `ProteusVR.exe` | Portable launcher and x86 LAA game host |
| `ProteusVR.Mod.dll` | Managed game integration |
| `ProteusVR.VR.dll` | VR rendering and runtime integration |
| `0Harmony.dll` | Pinned merged Harmony dependency |
| `openvr_api.dll` | Pinned Valve Windows x86 loader |
| `actions.json` | SteamVR input actions and localization |
| `bindings_*.json` (9 files) | [Controller defaults](motion-input.md#defaults-and-evidence) referenced relative to the action manifest |
| `README.txt` | Standalone player instructions |
| `LICENSE.txt` | ProteusVR MIT license |
| `LICENSE-OpenVR.txt` | Valve license |
| `THIRD-PARTY-NOTICES.txt` | Applicable third-party licenses and notices |
| `supported-proteus.sha256` | Relative paths and hashes of supported original game files |
| `SHA256SUMS.txt` | Checksums of the other 20 package files |

On first launch, the portable installer uses the manifests to verify its inputs and prepare a separate `Game` directory. The game files themselves are not included in the downloadable package. See the [launcher architecture](architecture.md#launcher-and-runtime-patching).

## Licensing

ProteusVR's original project material is licensed under the [MIT License](../LICENSE). Proteus is a separate proprietary game; its assemblies, assets and decompiled code must not be distributed with the mod. The Windows Framework and SteamVR runtime are system prerequisites. SDKs and other build tools are acquired separately.

The pinned distributed components permit redistribution subject to retaining their applicable licenses, copyright notices and disclaimers. The reviewed licenses do not require relicensing ProteusVR or a separate source offer. Keep the matching source, build recipe and dependency pins available. Valve's non-endorsement provision must remain with the loader.

### Distributed dependency inventory

The following inventory records both the directly distributed dependencies and the components incorporated into them. It is maintained alongside the [Harmony lock and license references](harmony.md#locked-dependencies-and-licenses) and the [OpenVR hashes and signature details](openvr.md#dependencies-and-provenance).

#### OpenVR Windows x86 loader and generated managed binding

**Provenance:** Valve OpenVR v2.5.1, `ae46a8dd0172580648c8922658a100439115d3eb`. The loader hash and Authenticode provenance, generated binding hash, and upstream license hash are recorded with the pinned acquisition. The binding is compiled into the VR assembly.

**Required notices:** Valve's BSD-3-Clause copyright, conditions and disclaimer in `LICENSE-OpenVR.txt`. The loader compiles Valve's checked-in JsonCpp amalgamation. `THIRD-PARTY-NOTICES.txt` carries Baptiste Lepilleur's copyright and the MIT terms offered by that amalgamation.

#### Harmony 2.4.3 for .NET Framework 4.8

**Provenance:** Pardeike `b79f2f1ac971e5bc224cda3efedbbb4084efbfb6`, locally built. ILRepack's list in the resulting assembly identifies the ten merged runtime DLLs.

**Required notices:** The original Harmony MIT notice and the component notices below, all in `THIRD-PARTY-NOTICES.txt`.

#### MonoMod Core 1.3.6, Utils 25.0.14, Backports 1.1.2 and ILHelpers 1.1.0

**Provenance:** Core and Utils use `a74a1cf0d15c5e82dfa6ef8bbe7a131b60bed3fd`. Backports and ILHelpers use `a1b82852b2574742776af08818487b90b0bfab93`. Core embeds four native exception helpers for Linux and macOS. Binary inspection found defined C++ allocation symbols in the macOS Arm64 helper alongside its system library dependency. The pinned build links through Zig Toolset 0.14.1.1.

**Required notices:** MonoMod MIT, .NET Foundation MIT for library code in Backports, and xxHash BSD-2-Clause for the implementation in `System.HashCode`. The notices also include the Zig MIT and the complete LLVM libc++ and libc++abi license texts with their exceptions from Zig 0.14.1.

#### MonoMod.Iced 1.21.0

**Provenance:** Bundled in the pinned MonoMod.Core package. The MonoMod source pins the Iced submodule at `c50f29b7bc305696895c075f3fc7719751426b12`.

**Required notices:** The Iced MIT notice from the Core package.

#### Mono.Cecil, Mdb, Pdb and Rocks 0.11.6

**Provenance:** The pinned package provides the four .NET Framework assemblies. The source tag includes the Mono symbol writer, Microsoft CCI PDB, and other separately attributed files.

**Required notices:** The Cecil MIT notice, its additional copyright notices and the Microsoft CCI MIT terms.

#### System.ValueTuple 4.5.0

**Provenance:** The locked Microsoft NuGet package contributes its `net47` asset to the merge. Its exact bytes are pinned and its `version.txt` records CoreFX revision `30ab651fcb4354552bd4891619a0bdd81e0ebdbf`.

**Required notices:** The original Microsoft MIT license and the package's third-party notice file.

### Upstream licensing references

- [Valve loader target](https://github.com/ValveSoftware/openvr/blob/ae46a8dd0172580648c8922658a100439115d3eb/src/CMakeLists.txt)
- [Pinned JsonCpp source and notice](https://github.com/ValveSoftware/openvr/blob/ae46a8dd0172580648c8922658a100439115d3eb/src/jsoncpp.cpp)
- [OpenVR pin and signature](openvr.md#dependencies-and-provenance)
- [Locked Harmony inputs](harmony.md#locked-dependencies-and-licenses)
- [MonoMod Core source](https://github.com/MonoMod/MonoMod/tree/a74a1cf0d15c5e82dfa6ef8bbe7a131b60bed3fd)
- [MonoMod Backports source](https://github.com/MonoMod/MonoMod/tree/a1b82852b2574742776af08818487b90b0bfab93/src/MonoMod.Backports)
- [Zig 0.14.1 runtime source](https://github.com/ziglang/zig/tree/0.14.1/lib)
- [Cecil source](https://github.com/jbevain/cecil/tree/0.11.6)
- [CCI license](https://github.com/jbevain/cecil/blob/0.11.6/symbols/pdb/Microsoft.Cci.Pdb/LICENSE)
- [ValueTuple package](https://www.nuget.org/packages/System.ValueTuple/4.5.0)
