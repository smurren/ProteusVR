param(
    [switch] $VR, [switch] $LargeAddressAware,
    [string] $PortableManifest, [string] $OutputDirectory, [string] $GameReferenceDirectory
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'src'
$out = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $PSScriptRoot 'local\build' }
$portableArgs = @()
$bootstrapSources = (Join-Path $source 'Bootstrap.cs'), (Join-Path $source 'ControllerMappings.cs')
if ($PortableManifest) {
    if (!$VR -or !$LargeAddressAware) { throw 'Portable builds require -VR and -LargeAddressAware.' }
    $manifest = (Resolve-Path -LiteralPath $PortableManifest).Path
    $portableArgs = '/define:PORTABLE_RELEASE', '/r:System.Core.dll', "/resource:$manifest,SupportedProteus"
    $bootstrapSources += (Join-Path $source 'PortableInstall.cs'), (Join-Path $source 'SteamLibraries.cs')
}
$harmony = Join-Path $PSScriptRoot 'local\deps\Harmony\Lib.Harmony\bin\Release\net48\0Harmony.dll'
if (!(Test-Path -LiteralPath $harmony -PathType Leaf)) {
    throw 'The locally built Harmony net48 DLL is missing. See docs/harmony.md.'
}
New-Item -ItemType Directory -Path $out -Force | Out-Null

$mod = Join-Path $out 'ProteusVR.Mod.dll'
$bootstrap = Join-Path $out 'ProteusVR.exe'
$addressSpace = Join-Path $PSScriptRoot 'openvr\ProcessAddressSpace.cs'

$modSources = (Join-Path $source 'Probe.cs'), (Join-Path $source 'CameraDiagnostic.cs')
& $compiler /nologo /noconfig /warnaserror /optimize+ /platform:x86 /target:library "/out:$mod" "/reference:$harmony" @modSources
if ($LASTEXITCODE -ne 0) { throw "Mod compilation failed ($LASTEXITCODE)." }

& $compiler /nologo /noconfig /warnaserror /optimize+ /platform:x86 /target:exe /r:System.dll "/out:$bootstrap" "/reference:$mod" @portableArgs @bootstrapSources $addressSpace
if ($LASTEXITCODE -ne 0) { throw "Bootstrap compilation failed ($LASTEXITCODE)." }

if ($LargeAddressAware) {
    $laaDir = Join-Path $out 'laa'
    New-Item -ItemType Directory -Path $laaDir -Force | Out-Null
    $laa = Join-Path $laaDir 'ProteusVR.exe'
    & (Join-Path $PSScriptRoot 'tools\Copy-LargeAddressAware.ps1') -Source $bootstrap -Destination $laa
    Write-Output "Built Large Address Aware bootstrap $laa."
}

Copy-Item -LiteralPath $harmony -Destination $out
Write-Output "Built $bootstrap and $mod with the local Harmony DLL."

if ($VR) {
    & (Join-Path $PSScriptRoot 'build-openvr.ps1') -VerifyOnly
    $sdk = Join-Path $PSScriptRoot 'local\deps\openvr'
    $game = if ($GameReferenceDirectory) { $GameReferenceDirectory } else { Join-Path $PSScriptRoot 'local\test\Proteus' }
    $gameReferences = 'Proteus.exe', 'Wuwei.dll', 'Tianxia.dll', 'Tao.OpenGl.dll', 'SDL2-CS.dll'
    $references = @($gameReferences | ForEach-Object {
        $file = Join-Path $game $_
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing private build reference $file." }
        "/reference:$file"
    })
    $shared = @('EyeTargets.cs', 'MotionInput.cs', 'NativeModule.cs', 'OpenGlSubmission.cs', 'ProcessAddressSpace.cs', 'ProbeLog.cs', 'Tracking.cs', 'VrSession.cs', 'WindowsContext.cs' |
        ForEach-Object { Join-Path (Join-Path $PSScriptRoot 'openvr') $_ })
    $vrSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'vr') -File -Filter '*.cs' |
        Sort-Object Name | Select-Object -ExpandProperty FullName)
    $vrAssembly = Join-Path $out 'ProteusVR.VR.dll'
    & $compiler /nologo /noconfig /warnaserror /optimize+ /unsafe /platform:x86 /target:library "/out:$vrAssembly" `
        "/reference:$harmony" /r:System.dll /r:System.Core.dll /r:System.Numerics.dll /r:System.Drawing.dll `
        @references @shared @vrSources (Join-Path $sdk 'openvr_api.cs')
    if ($LASTEXITCODE -ne 0) { throw "Integrated VR compilation failed ($LASTEXITCODE)." }
    foreach ($name in (& (Join-Path $PSScriptRoot 'tools\Get-MotionFiles.ps1'))) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "input\$name") -Destination $out
    }
    Copy-Item -LiteralPath (Join-Path $sdk 'openvr_api.dll') -Destination $out
    Copy-Item -LiteralPath (Join-Path $sdk 'LICENSE') -Destination (Join-Path $out 'LICENSE-OpenVR.txt')
    Write-Output "Built $vrAssembly with the pinned OpenVR binding and local game references."
}
