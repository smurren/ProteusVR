# OpenVR setup and diagnostics

ProteusVR uses Valve's OpenVR SDK to communicate with the installed SteamVR runtime. You need the pinned C# binding and matching 32-bit Windows loader, even on a 64-bit Windows installation.

## Acquire and verify

From the ProteusVR repository root in Windows PowerShell, run:

```powershell
.\build-openvr.ps1 -Acquire -VerifyOnly
```

The script downloads the required files from Valve's pinned GitHub source into `local/deps/openvr/`, verifies their SHA-256 hashes and checks the loader's Authenticode signature. This step requires `curl.exe` and internet access. It does not need game files or a running SteamVR session.

For subsequent builds, reuse the downloaded files. To check them offline, run:

```powershell
.\build-openvr.ps1 -VerifyOnly
```

Once verification succeeds, return to the [build guide](build.md#4-choose-how-you-want-to-build). You do not need to build or run the standalone probe to compile and play ProteusVR.

## Dependencies and provenance

| Item | Pinned value |
| --- | --- |
| Valve OpenVR SDK | `v2.5.1` |
| Source commit | `ae46a8dd0172580648c8922658a100439115d3eb` |
| Loader architecture | Windows x86 (PE32, machine `0x014c`) |
| System interface | `IVRSystem_022` |
| Compositor interface | `IVRCompositor_028` |
| Integrated motion input interface | [`IVRInput_010`](motion-input.md#abi-and-implementation-references) |

The matching generated C# binding and signed loader communicate with the installed SteamVR runtime. Do not substitute the x64 loader or mix interface versions.

| Upstream path | SHA-256 |
| --- | --- |
| `headers/openvr_api.cs` | `76320ea3d45b5f4e384895ec0dd48e27b61213f05f092d4213fb1ba76a83cc5c` |
| `bin/win32/openvr_api.dll` | `6fed734924b4b38faa6417a6c711e3a78d1b162b1fd3042b7d9908ec8d41d2b5` |
| `bin/win32/openvr_api.dll.sig` | `9fc1168c9ad923f1a8402763f195cf300492479886b504479443c57db946be71` |
| `LICENSE` | `f56ff606104d4ef18e617921a75c73ad73b5a1a1d70c69590c29de16919e04ad` |

Windows validates the embedded Valve Corp. Authenticode signature during acquisition. The adjacent `.sig` file is verified by hash, not by a separate signature-format check. The SDK is BSD-3-Clause licensed; the [release license inventory](release.md#licensing) also covers JsonCpp incorporated into the loader.

References: [Valve release](https://github.com/ValveSoftware/openvr/releases/tag/v2.5.1), [pinned source](https://github.com/ValveSoftware/openvr/tree/ae46a8dd0172580648c8922658a100439115d3eb), [license](https://github.com/ValveSoftware/openvr/blob/ae46a8dd0172580648c8922658a100439115d3eb/LICENSE).

## Standalone probe

The following is optional developer tooling. Use it to troubleshoot tracking, OpenGL rendering or texture submission independently of the game integration.

First prepare the [isolated game copy](build.md#prepare-the-test-copy). The probe uses the native x86 SDL2 library from the supported Steam build, whose SHA-256 is `a07c969c27b95b4f6d2d5cbf9be9571c3f2365463e282c6708cc91d3da272839`.

Build and run the standalone tests:

```powershell
.\build-openvr.ps1
.\local\openvr-probe\ProteusVR.OpenVrProbe.exe --self-test
.\local\openvr-probe\ProteusVR.OpenVrProbe.exe --desktop-test
```

The build copies SDL2 and the pinned Valve loader into `local/openvr-probe/` and uses the installed x86 .NET Framework compiler.

| Option | Purpose | SteamVR needed? |
| --- | --- | --- |
| `--self-test` | Test pose and projection math | No |
| `--desktop-test` | Test hidden OpenGL context, independent eye targets, mirror orientation and scene drawing | No |
| `--submit-test=1.0` | Submit one stereo pair at the recommended eye dimensions; report GL errors and address-space usage | Yes |
| No arguments | Exercise live tracking and stereo submission | Yes |

The live probe uses standing-space tracking, independent eye poses and projections, and a left-eye desktop mirror. Start SteamVR and confirm headset recognition before using the live tests.

```powershell
.\local\openvr-probe\ProteusVR.OpenVrProbe.exe --submit-test=1.0
```

## Startup diagnostics

If OpenVR initialization or submission fails, build the probe first and run:

```powershell
.\diagnose-openvr.ps1
```

The diagnostic script bounds the native initialization attempt and saves its reports under `local/`.

| Optional flag | Purpose |
| --- | --- |
| `-EnvironmentOnly` | Record launch context without initializing OpenVR |
| `-ValveWrapper` | Exercise the generated C# wrapper |
| `-CompareAppTypes` | Try a background application after a scene initialization failure |
| `-CompareOnFailure` | Compare with signed loaders in the installed SteamVR runtime, if available |

A normal SteamVR restart is a useful recovery check after a stalled initialization. A namespace wait timeout by itself does not establish the root cause. Reports may include local paths and account details; redact personal information before sharing them.

For API details, see Valve's [OpenGL sample](https://github.com/ValveSoftware/openvr/tree/v2.5.1/samples/hellovr_opengl) and [compositor overview](https://github.com/ValveSoftware/openvr/wiki/IVRCompositor_Overview).
