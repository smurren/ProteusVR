param(
    [string] $GameDirectory = (Join-Path $PSScriptRoot '..\local\test\Proteus'),
    [ValidateRange(1, 180)] [int] $Seconds = 45,
    [switch] $DirectInputOnly,
    [string] $Mapping,
    [switch] $UseCatalog
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$local = (Resolve-Path -LiteralPath (Join-Path $root 'local')).Path
$game = (Resolve-Path -LiteralPath $GameDirectory).Path
if (!$game.StartsWith($local + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Pass an isolated game copy under local/.'
}

$expected = [ordered]@{
    'SDL2.dll' = 'A07C969C27B95B4F6D2D5CBF9BE9571C3F2365463E282C6708CC91D3DA272839'
    'SDL2-CS.dll' = '38D0AF6E7E4550DE93B6736793AFB7567B2F1CED12FD04D869145917E08E6106'
    'Wuwei.dll' = '5762E1D344776986B672911EB729FD5137D737B4161460540FBB3C0A7EC1C418'
}
foreach ($name in $expected.Keys) {
    $binary = Join-Path $game $name
    if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne $expected[$name]) {
        throw "The probe requires the supported Steam build of $name."
    }
}

$fixture = Join-Path $local ('controller-probe\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
foreach ($name in $expected.Keys) {
    Copy-Item -LiteralPath (Join-Path $game $name) -Destination $fixture
}
$config = Join-Path $game 'MonoGameJoystick.cfg'
if (Test-Path -LiteralPath $config -PathType Leaf) {
    Copy-Item -LiteralPath $config -Destination $fixture
    Write-Output 'Raw fallback: using a copy of MonoGameJoystick.cfg from the isolated game.'
} else {
    Write-Output 'Raw fallback: Wuwei will generate its default MonoGameJoystick.cfg inside the probe folder.'
}

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$exe = Join-Path $fixture 'ControllerProbe.exe'
$compilerArgs = @(
    '/nologo', '/noconfig', '/warnaserror', '/optimize+', '/platform:x86', "/out:$exe",
    '/r:System.dll', '/r:System.Core.dll', "/r:$(Join-Path $fixture 'Wuwei.dll')",
    "/r:$(Join-Path $fixture 'SDL2-CS.dll')", (Join-Path $PSScriptRoot 'ControllerProbe.cs'),
    (Join-Path $root 'src\ControllerMappings.cs')
)
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "Controller probe compilation failed ($LASTEXITCODE)." }

$previousMapping = $env:SDL_GAMECONTROLLERCONFIG
Push-Location -LiteralPath $fixture
try {
    if ($PSBoundParameters.ContainsKey('Mapping')) {
        $env:SDL_GAMECONTROLLERCONFIG = $Mapping
    }
    $backend = if ($DirectInputOnly) { 'DirectInputOnly' } else { 'Default' }
    if ($UseCatalog) { & $exe $Seconds $backend 'Catalog' }
    else { & $exe $Seconds $backend }
    if ($LASTEXITCODE -ne 0) { throw "Controller probe failed ($LASTEXITCODE)." }
} finally {
    $env:SDL_GAMECONTROLLERCONFIG = $previousMapping
    Pop-Location
}
