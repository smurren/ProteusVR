param([switch] $LargeAddressAware)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $root 'build.ps1') -LargeAddressAware:$LargeAddressAware
$game = Join-Path $root 'local\test\Proteus'
$build = Join-Path $root 'local\build'
$fixture = Join-Path $root ('local\audio-smoke\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $fixture | Out-Null

foreach ($name in 'SDL2.dll', 'SDL2-CS.dll', 'SDL2_mixer.dll', 'libogg-0.dll', 'libvorbis-0.dll', 'libvorbisfile-3.dll') {
    Copy-Item -LiteralPath (Join-Path $game $name) -Destination $fixture
}
$bootstrap = if ($LargeAddressAware) { Join-Path $build 'laa\ProteusVR.exe' } else { Join-Path $build 'ProteusVR.exe' }
Copy-Item -LiteralPath $bootstrap, (Join-Path $build 'ProteusVR.Mod.dll') -Destination $fixture
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $compiler /nologo /noconfig /warnaserror /platform:x86 /reference:System.dll "/out:$fixture\Proteus.exe" `
    "/reference:$fixture\SDL2-CS.dll" (Join-Path $PSScriptRoot 'AudioStandIn.cs')
if ($LASTEXITCODE -ne 0) { throw 'Audio fixture compilation failed.' }

$exe = Join-Path $fixture 'ProteusVR.exe'
$previousAudioDriver = $env:SDL_AUDIODRIVER
$previousDiskAudioFile = $env:SDL_DISKAUDIOFILE
try {
    # The normal launch must honor SDL's inherited driver and mix real samples.
    # The disk driver keeps this test silent even though --mute is absent.
    $env:SDL_AUDIODRIVER = 'disk'
    $env:SDL_DISKAUDIOFILE = Join-Path $fixture 'normal.raw'
    & $exe --no-render-hook disk
    if ($LASTEXITCODE -ne 0) { throw "Normal mixer fixture failed. See $fixture." }
    $samples = [IO.File]::ReadAllBytes($env:SDL_DISKAUDIOFILE)
    if (![Array]::Exists($samples, [Predicate[byte]] { param($sample) $sample -ne 0 })) {
        throw "Normal mixer fixture produced no signal. See $fixture."
    }
    $env:SDL_DISKAUDIOFILE = Join-Path $fixture 'muted.raw'
    & $exe --mute --no-render-hook dummy
    if ($LASTEXITCODE -ne 0 -or (Test-Path -LiteralPath $env:SDL_DISKAUDIOFILE)) {
        throw "Muted mixer fixture failed. See $fixture."
    }
}
finally {
    $env:SDL_AUDIODRIVER = $previousAudioDriver
    $env:SDL_DISKAUDIOFILE = $previousDiskAudioFile
}
Write-Output 'Normal and muted SDL mixer smoke tests passed.'
