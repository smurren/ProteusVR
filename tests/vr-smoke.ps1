param(
    [switch] $FullSizeGl, [switch] $LargeAddressAware, [switch] $CanopyCrossingGate, [switch] $MultisampleGl,
    [string] $PreparedReleaseGame
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $root 'build.ps1') -VR -LargeAddressAware:$LargeAddressAware

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$build = Join-Path $root 'local\build'
$game = Join-Path $root 'local\test\Proteus'
$fixture = Join-Path $root 'local\vr-smoke'
if ($PreparedReleaseGame) {
    $game = (Resolve-Path -LiteralPath $PreparedReleaseGame).Path
    $fixture = Join-Path $root ('local\vr-smoke-release-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
}
New-Item -Path $fixture -ItemType Directory -Force | Out-Null

$references = @('Proteus.exe', 'Wuwei.dll', 'Tianxia.dll', 'Tao.OpenGl.dll', 'SDL2-CS.dll' | ForEach-Object {
    Copy-Item -LiteralPath (Join-Path $game $_) -Destination $fixture
    "/r:$(Join-Path $fixture $_)"
})
foreach ($file in 'SDL2.dll', 'KopiLua.dll', 'KopiLuaInterface.dll') {
    Copy-Item -LiteralPath (Join-Path $game $file) -Destination $fixture
}
foreach ($file in 'ProteusVR.exe', 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll', '0Harmony.dll') {
    $path = if ($PreparedReleaseGame -and $file -ne 'ProteusVR.exe') { Join-Path $game $file }
    elseif ($LargeAddressAware -and $file -eq 'ProteusVR.exe') { Join-Path $build 'laa\ProteusVR.exe' }
    else { Join-Path $build $file }
    Copy-Item -LiteralPath $path -Destination $fixture
}
$assembly = Join-Path $fixture 'ProteusVR.VR.dll'
$inputRoot = if ($PreparedReleaseGame) { $game } else { $build }
foreach ($file in (& (Join-Path $root 'tools\Get-MotionFiles.ps1') -Directory $inputRoot)) {
    Copy-Item -LiteralPath (Join-Path $inputRoot $file) -Destination $fixture
}
if ([Reflection.AssemblyName]::GetAssemblyName($assembly).ProcessorArchitecture -ne 'X86') {
    throw 'The VR assembly must target x86.'
}

$exe = Join-Path $fixture 'ProteusVR.VRSmoke.exe'
$compilerOutput = $exe
if ($LargeAddressAware) {
    $normal = Join-Path $fixture 'normal'
    New-Item -Path $normal -ItemType Directory -Force | Out-Null
    $compilerOutput = Join-Path $normal 'ProteusVR.VRSmoke.exe'
}
& $compiler /nologo /noconfig /warnaserror /optimize+ /platform:x86 "/out:$compilerOutput" @references `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Numerics.dll "/r:$assembly" "/r:$(Join-Path $fixture '0Harmony.dll')" `
    (Join-Path $root 'openvr\Desktop.cs') (Join-Path $PSScriptRoot 'VrSmoke.cs') (Join-Path $PSScriptRoot 'HerbSmoke.cs') `
    (Join-Path $PSScriptRoot 'TitleLifecycleSmoke.cs') (Join-Path $PSScriptRoot 'CloudSmoke.cs') `
    (Join-Path $PSScriptRoot 'MotionSmoke.cs') (Join-Path $PSScriptRoot 'EnvironmentalSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw "VR fixture compilation failed ($LASTEXITCODE)." }
if ($LargeAddressAware) {
    & (Join-Path $root 'tools\Copy-LargeAddressAware.ps1') -Source $compilerOutput -Destination $exe
}
Push-Location -LiteralPath $fixture
$previousAudioDriver = $env:SDL_AUDIODRIVER
try {
    $env:SDL_AUDIODRIVER = 'dummy'
    & $exe
    if ($LASTEXITCODE -ne 0) { throw "VR smoke test failed ($LASTEXITCODE)." }
    if ($FullSizeGl) {
        & $exe --full-size-gl
        if ($LASTEXITCODE -ne 0) { throw "Full-size GL pixel test failed ($LASTEXITCODE)." }
    }
    if ($MultisampleGl) {
        & $exe --msaa-gl
        if ($LASTEXITCODE -ne 0) { throw "Multisample GL test failed ($LASTEXITCODE)." }
    }
    if ($CanopyCrossingGate) {
        & $exe --canopy-crossing-gate
        if ($LASTEXITCODE -ne 0) { throw "Canopy crossing gate failed ($LASTEXITCODE)." }
    }
}
finally {
    $env:SDL_AUDIODRIVER = $previousAudioDriver
    Pop-Location
}

# No Valve DLL is deployed to the fixture. Confirm the production startup guard
# rejects this before the game entry point or any SteamVR APIs are invoked.
if (Test-Path -LiteralPath (Join-Path $fixture 'openvr_api.dll')) { throw 'VR fixture must have no runtime DLL.' }
$previousCanopyPitchStrength = $env:PROTEUSVR_CANOPY_PITCH_STRENGTH
$previousCanopyCenterStrength = $env:PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH
try {
    $env:PROTEUSVR_CANOPY_PITCH_STRENGTH = '0.75'
    $env:PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH = '0.85'
    $bootstrap = Start-Process -FilePath (Join-Path $fixture 'ProteusVR.exe') -ArgumentList '--vr', '--mute' -WindowStyle Hidden -PassThru -Wait
    $vrLog = Join-Path $fixture 'ProteusVR-VR.log'
    if ($bootstrap.ExitCode -ne 1 -or !(Select-String -LiteralPath $vrLog -SimpleMatch 'openvr_api.dll')) {
        throw 'The integrated bootstrap did not reject a missing native loader before launching the game.'
    }
    if (@(Select-String -LiteralPath $vrLog -SimpleMatch 'Canopy pitch strength (development): 0.75').Count -ne 1) {
        throw 'The effective canopy pitch strength was not logged once at startup.'
    }
    if (@(Select-String -LiteralPath $vrLog -SimpleMatch 'Canopy virtual-center strength (development): 0.85').Count -ne 1) {
        throw 'The effective canopy virtual-center strength was not logged once at startup.'
    }
}
finally {
    $env:PROTEUSVR_CANOPY_PITCH_STRENGTH = $previousCanopyPitchStrength
    $env:PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH = $previousCanopyCenterStrength
}

$proc = Start-Process -FilePath $exe -ArgumentList '--simulate-timeout' -WindowStyle Hidden -PassThru
if (!$proc.WaitForExit(5000)) {
    $proc.Kill()
    throw 'The test process remained alive past its startup deadline.'
}
if ($proc.ExitCode -eq 0 -or
    !(Select-String -LiteralPath (Join-Path $fixture 'VrDeadline.log') -SimpleMatch 'OpenVR startup timed out.')) {
    throw 'Expected a deadline exit and a recovery diagnostic.'
}
Write-Output 'Integrated VR startup failure and deadline checks passed.'
if ($PreparedReleaseGame) { Write-Output "Tested packaged renderer from $game in $fixture." }
