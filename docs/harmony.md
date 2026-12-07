# Building Harmony

ProteusVR uses Harmony to patch the original game's managed code at runtime. The mod needs the merged Harmony 2.4.3 DLL built for .NET Framework 4.8, not a different Harmony release or a modern .NET target.

This is a one-time dependency setup for the [source build](build.md). Use Windows PowerShell from the ProteusVR repository root. Git and an internet connection to the official Microsoft, GitHub and NuGet sources are needed for the initial setup.

## Local source build

### 1. Download and verify the .NET SDK

Use Microsoft's **.NET SDK 10.0.404 for Windows x64 (ZIP)**. It is installed privately under `local/deps/sdk/`, so you do not need to change your system-wide SDK installation.

The following commands locate the pinned SDK download in Microsoft's official [release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json), download it and verify its SHA-512 hash before extraction:

```powershell
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path .\local\deps -Force | Out-Null
$deps = (Resolve-Path .\local\deps).Path
$sdkDir = Join-Path $deps 'sdk'
$sdkZip = Join-Path $deps 'dotnet-sdk-10.0.404-win-x64.zip'
if (Test-Path -LiteralPath $sdkDir) { throw 'Move the existing SDK folder aside first.' }

$metadata = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
$sdkRelease = $metadata.releases | ForEach-Object { $_.sdk; $_.sdks } |
    Where-Object { $_.version -eq '10.0.404' } | Select-Object -First 1
$download = $sdkRelease.files | Where-Object {
    $_.rid -eq 'win-x64' -and $_.url -like '*/dotnet-sdk-10.0.404-win-x64.zip'
} | Select-Object -First 1
if (-not $download) { throw 'Pinned Windows x64 SDK ZIP not found.' }

curl.exe -fL $download.url -o $sdkZip
if ($LASTEXITCODE -ne 0) { throw 'SDK download failed.' }
$expected = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
if ((Get-FileHash -LiteralPath $sdkZip -Algorithm SHA512).Hash -ne $expected) {
    throw 'SDK archive hash does not match the pinned value.'
}
Expand-Archive -LiteralPath $sdkZip -DestinationPath $sdkDir -ErrorAction Stop
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
& (Join-Path $sdkDir 'dotnet.exe') --version
```

The last command should report `10.0.404`. Keep the verified SDK for subsequent builds, and continue in this PowerShell session so the SDK skips development certificate generation and user PATH updates. [Microsoft .NET CLI settings](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-environment-variables)

### 2. Get the pinned Harmony source

Clone the official Harmony tag and verify the exact source commit. Use a fresh destination; if you already have an accepted build, keep it separately rather than overwriting it.

```powershell
git clone --depth 1 --branch v2.4.3 https://github.com/pardeike/Harmony.git local/deps/Harmony
if ($LASTEXITCODE -ne 0 -or (git -C local/deps/Harmony rev-parse HEAD) -ne 'b79f2f1ac971e5bc224cda3efedbbb4084efbfb6') {
    throw 'Harmony checkout does not match the pinned revision.'
}
```

### 3. Restore and compile

Run the following block from the ProteusVR root. The restore uses the checked-in NuGet lock file and trusted signer configuration. The build compiles only the `net48` target and merges its runtime dependencies using the upstream ILRepack target.

```powershell
$deps = (Resolve-Path local/deps).Path
$sdk = Join-Path $deps 'sdk\dotnet.exe'
$lock = (Resolve-Path deps/Harmony.net48.lock.json).Path
$config = (Resolve-Path deps/Harmony.NuGet.Config).Path
$env:DOTNET_CLI_HOME = Join-Path $deps 'cli-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $deps 'nuget-http-cache'
$env:NUGET_SCRATCH = Join-Path $deps 'nuget-scratch'
Push-Location (Join-Path $deps 'Harmony')
try {
    & $sdk restore .\Lib.Harmony\Lib.Harmony.csproj -p:TargetFrameworks=net48 --locked-mode --lock-file-path $lock --configfile $config --packages "$deps\packages"
    if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed.' }
    & $sdk build .\Lib.Harmony\Lib.Harmony.csproj -c Release -f net48 --no-restore `
        -p:TargetFrameworks=net48 -p:GeneratePackageOnBuild=false -p:UseSharedCompilation=false `
        -p:DebugType=none -p:DebugSymbols=false -p:CopyDebugSymbolFilesFromPackages=false -p:DebugInfo=false
    if ($LASTEXITCODE -ne 0) { throw 'Harmony build failed.' }
}
finally { Pop-Location }
```

The environment variables apply to the current PowerShell session. These release options disable compiler symbols, copied dependency PDBs and ILRepack debug output, avoiding machine-specific paths in the merged DLL while retaining Release optimizations.

### 4. Verify the result

The build should produce `local/deps/Harmony/Lib.Harmony/bin/Release/net48/0Harmony.dll`.

```powershell
$dll = '.\local\deps\Harmony\Lib.Harmony\bin\Release\net48\0Harmony.dll'
$expected = '02e21455ec54e7ef4eac35e1843f088d134ef7c107ccf4b36bd9a112525de196'
if ((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne $expected) {
    throw 'Harmony DLL hash does not match the pinned release build.'
}
.\tests\harmony-smoke.ps1 -HarmonyPath $dll
```

The smoke test checks patching, invocation and unpatching in a 32-bit STA process. If the hash and test pass, Harmony is ready to use. Return to the [build guide](build.md#3-prepare-the-dependencies) to prepare OpenVR.

Keep the DLL and the package cache under `local/`. The release packager expects the verified `.nupkg` archives in `local/deps/packages/<id>/<version>/` as well as the merged DLL.

## Troubleshooting and offline builds

- A locked restore failure should be investigated rather than resolved by changing package versions or disabling signature checks.
- If the merged DLL has a different hash, check the pinned SDK, source revision, restore inputs and build options. Start from a clean Harmony checkout rather than combining outputs from different builds.
- To rebuild offline, use only previously signature-verified `.nupkg` archives. Place them in a local feed, add `--source <local-feed-directory> -p:NuGetAudit=false` to the restore command, and set `NUGET_CERT_REVOCATION_MODE` to `offline` for that restore. Retain the lock file and trusted signer configuration; use a separate package cache if necessary. Restore the previous environment settings after the offline build. This option is not intended to bypass online verification of new inputs.

## Provenance and compatibility

| Item | Pinned value |
| --- | --- |
| Harmony tag | `v2.4.3` |
| Source commit | `b79f2f1ac971e5bc224cda3efedbbb4084efbfb6` |
| SDK | .NET SDK `10.0.404` Windows x64 |
| ILRepack | `2.0.46` |
| Target | .NET Framework 4.8 |
| Assembly version | `2.4.3.0` |
| Merged DLL SHA-256 | `02e21455ec54e7ef4eac35e1843f088d134ef7c107ccf4b36bd9a112525de196` |

The official tag points to an unsigned commit, so verify the full commit ID. The merged DLL is MSIL and references only `mscorlib`, `System` and `System.Core` externally. It includes ten merged runtime assemblies and has no PE debug directory. The pinned recipe produced identical DLL hashes in three clean checkouts, including one with spaces in its path.

References: [Harmony release](https://github.com/pardeike/Harmony/releases/tag/v2.4.3), [pinned source](https://github.com/pardeike/Harmony/commit/b79f2f1ac971e5bc224cda3efedbbb4084efbfb6), [project file](https://github.com/pardeike/Harmony/blob/v2.4.3/Lib.Harmony/Lib.Harmony.csproj), [merge target](https://github.com/pardeike/Harmony/blob/v2.4.3/Lib.Harmony/ILRepack.targets).

## Locked dependencies and licenses

The [net48 lock file](../deps/Harmony.net48.lock.json) records all 12 resolved versions and NuGet content hashes. The [NuGet configuration](../deps/Harmony.NuGet.Config) restricts the trusted signers. For a distributable build, verify the restored archives from the same PowerShell session as the restore:

```powershell
$archives = (Get-ChildItem "$deps\packages" -Recurse -Filter '*.nupkg' -File).FullName
& $sdk nuget verify --all --configfile $config $archives
```

Review any warnings, compare the reported content hashes with the lock file, and check the raw archive SHA-256 pins in [Package-Release.ps1](../tools/Package-Release.ps1).

| Package | Version | License and use |
| --- | --- | --- |
| MonoMod.Core | 1.3.6 | MIT. Precompiled runtime input with `MonoMod.Iced.dll` 1.21.0.0 and embedded native exception helpers. |
| MonoMod.Utils | 25.0.14 | MIT. Precompiled runtime input. |
| MonoMod.Backports | 1.1.2 | MIT. Precompiled runtime input with .NET library backports and xxHash code under BSD-2-Clause. |
| MonoMod.ILHelpers | 1.1.0 | MIT. Precompiled runtime input. |
| Mono.Cecil | 0.11.6 | MIT. Precompiled Cecil, Mdb, Pdb and Rocks runtime inputs. |
| System.ValueTuple | 4.5.0 | MIT. Precompiled runtime input. Package includes third-party notices. |
| ILRepack.Lib.MSBuild.Task | 2.0.46 | MIT. Precompiled build task incorporating ILRepack 2.0.46. |
| Microsoft.NETFramework.ReferenceAssemblies | 1.0.3 | MIT per package license URL. Build-only metapackage. |
| Microsoft.NETFramework.ReferenceAssemblies.net48 | 1.0.3 | MIT per package license URL. Precompiled reference assemblies used for compilation. |
| Microsoft.SourceLink.GitHub | 8.0.0 | MIT. Precompiled build task. |
| Microsoft.SourceLink.Common | 8.0.0 | MIT. Precompiled build task. |
| Microsoft.Build.Tasks.Git | 8.0.0 | MIT. Precompiled build task. |

Harmony and the ProteusVR binaries are built locally. ILRepack merges ten precompiled runtime DLLs from the pinned packages; the SDK and build tasks are separate build tools. The SDK license and notices are provided in `local/deps/sdk/`. The public package retains the applicable runtime notices, including the MonoMod native helpers, .NET backports, xxHash, and separately attributed Cecil code. See the [release license inventory](release.md#licensing).

### Upstream license and verification references

- [Harmony](https://github.com/pardeike/Harmony/blob/v2.4.3/LICENSE)
- [MonoMod](https://github.com/MonoMod/MonoMod/blob/reorganize/LICENSE)
- [Iced](https://github.com/icedland/iced/blob/v1.21.0/LICENSE.txt)
- [Cecil](https://github.com/jbevain/cecil/blob/0.11.6/LICENSE.txt)
- [System.ValueTuple](https://www.nuget.org/packages/System.ValueTuple/4.5.0)
- [ILRepack task](https://github.com/ravibpatel/ILRepack.Lib.MSBuild.Task/releases/tag/v2.0.46)
- [Microsoft reference assemblies](https://github.com/microsoft/dotnet/blob/master/LICENSE)
- [SourceLink](https://github.com/dotnet/sourcelink/blob/ce7339775f8ada5b16c72a874f591c8cd5722c6b/LICENSE)
- [NuGet repository signing certificate information](https://devblogs.microsoft.com/dotnet/the-nuget-org-repository-signing-certificate-will-be-updated-as-soon-as-april-8th-2024/)
- [Microsoft author signing certificate information](https://devblogs.microsoft.com/dotnet/microsoft-author-signing-certificate-update-2026/)
