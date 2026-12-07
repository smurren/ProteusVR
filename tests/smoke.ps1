param([switch] $LargeAddressAware)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$build = Join-Path $root 'local\build'
$testDir = Join-Path $root 'local\smoke'
New-Item -ItemType Directory -Path $testDir -Force | Out-Null

& (Join-Path $root 'build.ps1') -LargeAddressAware:$LargeAddressAware
$bootstrapBuild = Join-Path $build 'ProteusVR.exe'
if ($LargeAddressAware) {
    $normal = [IO.File]::ReadAllBytes($bootstrapBuild)
    $pe = [BitConverter]::ToInt32($normal, 0x3c)
    $bootstrapBuild = Join-Path $build 'laa\ProteusVR.exe'
    $laa = [IO.File]::ReadAllBytes($bootstrapBuild)
    if ($normal.Length -ne $laa.Length -or ($normal[$pe + 22] -band 0x20) -or
        ($laa[$pe + 22] -bxor $normal[$pe + 22]) -ne 0x20) { throw 'Unexpected LAA PE flags.' }
    $laa[$pe + 22] = $normal[$pe + 22]
    if ([Convert]::ToBase64String($laa) -cne [Convert]::ToBase64String($normal)) {
        throw 'The experiment differs from the normal bootstrap outside the PE flag.'
    }
    $normalSpace = & (Join-Path $build 'ProteusVR.exe') --address-space
    if ($LASTEXITCODE -ne 0 -or $normalSpace -notmatch '0x7FFEFFFF.*free=.*largest free=') { throw 'Unexpected normal address-space report.' }
    $largeSpace = & $bootstrapBuild --address-space
    if ($LASTEXITCODE -ne 0 -or $largeSpace -notmatch '0xFFFEFFFF.*free=.*largest free=.*0x[89A-F][0-9A-F]{7}') {
        throw 'The LAA smoke test expects Windows x64 and a free block above 2 GiB.'
    }
    Write-Output $normalSpace, $largeSpace
}
$outputs = 'ProteusVR.exe', 'ProteusVR.Mod.dll'
foreach ($file in $outputs) {
    $path = if ($file -eq 'ProteusVR.exe') { $bootstrapBuild } else { Join-Path $build $file }
    if ([Reflection.AssemblyName]::GetAssemblyName($path).ProcessorArchitecture -ne 'X86') {
        throw "$file must target x86."
    }
    Copy-Item -LiteralPath $path -Destination $testDir
}

$standIn = Join-Path $testDir 'Proteus.exe'
& $compiler /nologo /noconfig /warnaserror /platform:x86 "/out:$standIn" (Join-Path $PSScriptRoot 'StandIn.cs')
if ($LASTEXITCODE -ne 0) { throw "Stand-in compilation failed ($LASTEXITCODE)." }

$bootstrap = Join-Path $testDir 'ProteusVR.exe'
$log = Join-Path $testDir 'ProteusVR.log'
$forwarded = Join-Path $testDir 'forwarded-args.txt'

function Test-Launch($arguments, $expected) {
    & $bootstrap --mute @arguments
    if ($LASTEXITCODE -ne 0) { throw "Bootstrap exited with $LASTEXITCODE." }
    $actual = [IO.File]::ReadAllLines($forwarded)
    if ($actual.Length -ne $expected.Length) { throw 'Unexpected argument count.' }
    for ($i = 0; $i -lt $actual.Length; $i++) {
        if ($actual[$i] -cne $expected[$i]) { throw "Unexpected forwarded argument at index $i." }
    }
    if ((Get-Content -LiteralPath $log -Tail 1) -cne 'Proteus entry point returned.') {
        throw 'Missing successful return log.'
    }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Game audio muted | SDL audio driver: dummy').Count -ne 1) {
        throw 'Expected muted startup.'
    }
}

Test-Launch @() @('-window')
Test-Launch @('two words', '--probe') @('two words', '--probe', '-window')
Test-Launch @('two words', '-WINDOW', '--probe', '-window') @('two words', '-WINDOW', '--probe')
Test-Launch @('windowed preset', '--probe') @('windowed preset', '--probe')
Test-Launch @('--no-default-window', '--mute') @()
Test-Launch @('two words', '--no-default-window', '--probe') @('two words', '--probe')
Test-Launch @('--no-default-window', '-window') @('-window')
if (!(Select-String -LiteralPath $log -SimpleMatch 'hook unavailable')) {
    throw 'Missing diagnostic dependency should be logged while startup succeeds.'
}

$failure = Start-Process -FilePath $bootstrap -ArgumentList '--mute', '--throw' -WindowStyle Hidden -PassThru -Wait
if ($failure.ExitCode -ne 1 -or
    (Get-Content -LiteralPath $log -Tail 1) -cne 'InvalidOperationException: Intentional smoke test failure.') {
    throw 'Bootstrap failed to report the intentional exception.'
}

$renderDir = Join-Path $root 'local\render-smoke'
New-Item -ItemType Directory -Path $renderDir -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $build '0Harmony.dll'), $standIn -Destination $renderDir
foreach ($file in $outputs) {
    $path = if ($file -eq 'ProteusVR.exe') { $bootstrapBuild } else { Join-Path $build $file }
    Copy-Item -LiteralPath $path -Destination $renderDir
}
$tianxia = Join-Path $renderDir 'Tianxia.dll'
& $compiler /nologo /noconfig /warnaserror /target:library "/out:$tianxia" (Join-Path $PSScriptRoot 'TerrainRenderer.cs')
if ($LASTEXITCODE -ne 0) { throw "Terrain fixture compilation failed ($LASTEXITCODE)." }

$bootstrap = Join-Path $renderDir 'ProteusVR.exe'
$log = Join-Path $renderDir 'ProteusVR.log'
$forwarded = Join-Path $renderDir 'forwarded-args.txt'
Test-Launch @('--render') @('--render', '-window')
$actual = @(Get-Content -LiteralPath $log)
if ($actual.Count -ne 5 -or
    $actual[2] -cne 'TerrainRenderer.CameraStartRender hook installed.' -or
    $actual[3] -cne 'TerrainRenderer.CameraStartRender first invocation | farDist=4.5') {
    throw 'Expected a single render hook installation and invocation.'
}

Test-Launch @('--render', '--no-render-hook') @('--render', '-window')
if (@(Get-Content -LiteralPath $log).Count -ne 3) {
    throw 'The disabled render hook should leave only the muted bootstrap log lines.'
}
Write-Output 'Bootstrap smoke tests passed.'
