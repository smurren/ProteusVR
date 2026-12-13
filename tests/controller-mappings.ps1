param([string] $GameDirectory = (Join-Path $PSScriptRoot '..\local\test\Proteus'))

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$local = (Resolve-Path -LiteralPath (Join-Path $root 'local')).Path
$game = (Resolve-Path -LiteralPath $GameDirectory).Path
if (!$game.StartsWith($local + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Pass an isolated game copy under local/.'
}

$sdl = Join-Path $game 'SDL2.dll'
if ((Get-FileHash -LiteralPath $sdl).Hash -cne 'A07C969C27B95B4F6D2D5CBF9BE9571C3F2365463E282C6708CC91D3DA272839') {
    throw 'Expected the native SDL binary from the supported Steam build.'
}
$fixture = Join-Path $local ('controller-mappings\' + [Guid]::NewGuid().ToString('N'))
& (Join-Path $root 'build.ps1') -OutputDirectory $fixture
Copy-Item -LiteralPath $sdl, (Join-Path $game 'SDL2-CS.dll'), (Join-Path $game 'Wuwei.dll') -Destination $fixture

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$previousMapping = $env:SDL_GAMECONTROLLERCONFIG
$previousXInput = $env:SDL_XINPUT_ENABLED
$previousAudio = $env:SDL_AUDIODRIVER

function Read-Mappings([string] $Executable) {
    $lines = @(& $Executable --mute --no-render-hook | Where-Object { $_.StartsWith('Mapping ') })
    if ($LASTEXITCODE -ne 0 -or $lines.Count -ne 5) { throw "Mapping fixture failed in $Executable." }
    $lines
}

function Assert-Mappings([string] $Case, [string[]] $Expected) {
    $actual = Read-Mappings '.\ProteusVR.exe'
    if (Compare-Object $Expected $actual -CaseSensitive) {
        throw "Unexpected SDL mapping result for $Case. Actual: $($actual -join '; ')"
    }
    Write-Output "SDL 2.0.1 x86 mapping check passed for $Case."
}

Push-Location -LiteralPath $fixture
try {
    & $compiler /nologo /warnaserror /platform:x86 /out:Proteus.exe /r:SDL2-CS.dll /r:Wuwei.dll `
        (Join-Path $PSScriptRoot 'ControllerMappingStandIn.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Controller mapping fixture compilation failed.' }

    $env:SDL_XINPUT_ENABLED = '1'
    $env:SDL_AUDIODRIVER = 'dummy'
    $env:SDL_GAMECONTROLLERCONFIG = $null
    $stock = Read-Mappings '.\Proteus.exe'
    $xinput = $stock | Where-Object { $_ -clike 'Mapping XInput=*,X360 Controller,*' }
    if (!$xinput -or $stock -cnotcontains 'Mapping DualShock4=' -or $stock -cnotcontains 'Mapping DualSense=') {
        throw 'Unexpected stock SDL mapping baseline.'
    }

    $dualShock = '4c05cc09000000000000504944564944'
    $dualSense = '4c05e60c000000000000504944564944'
    $bindings = 'a:b1,b:b2,x:b0,y:b3,leftshoulder:b4,rightshoulder:b5,back:b8,start:b9,leftstick:b10,rightstick:b11,dpup:h0.1,dpright:h0.2,dpdown:h0.4,dpleft:h0.8,leftx:a0,lefty:a1,rightx:a2,righty:a5,lefttrigger:a3,righttrigger:a4,'
    $shockRow = "Mapping DualShock4=$dualShock,Sony DualShock 4,$bindings"
    $senseRow = "Mapping DualSense=$dualSense,Sony DualSense,$bindings"
    $stockPaths = @($xinput, 'Mapping External=', 'Mapping Unknown=')
    $catalog = @($shockRow, $senseRow) + $stockPaths
    Assert-Mappings 'catalog without user rows' $catalog

    $env:SDL_GAMECONTROLLERCONFIG = "invalid row`n$dualSense,missing bindings separator"
    Assert-Mappings 'malformed user rows' $catalog

    $extra = '00112233445566778899aabbccddeeff,User test controller,b:b3,'
    $env:SDL_GAMECONTROLLERCONFIG = @(
        'invalid row', ($dualSense.ToUpperInvariant() + ',User DualSense,a:b9,leftx:a1,'), $extra
    ) -join "`n"
    Assert-Mappings 'DualSense and additional user mappings' @(
        $shockRow, "Mapping DualSense=$dualSense,User DualSense,a:b9,leftx:a1,", $xinput,
        "Mapping External=$extra", 'Mapping Unknown='
    )

    $env:SDL_GAMECONTROLLERCONFIG = "$dualShock,User DualShock,a:b9,`nxinput,User XInput,a:b4,"
    Assert-Mappings 'DualShock 4 and XInput overrides' @(
        "Mapping DualShock4=$dualShock,User DualShock,a:b9,", $senseRow,
        'Mapping XInput=00000000000000000000000000000000,User XInput,a:b4,', 'Mapping External=', 'Mapping Unknown='
    )

    $env:SDL_GAMECONTROLLERCONFIG = $null
    Assert-Mappings 'repeat startup' $catalog
}
finally {
    Pop-Location
    $env:SDL_GAMECONTROLLERCONFIG = $previousMapping
    $env:SDL_XINPUT_ENABLED = $previousXInput
    $env:SDL_AUDIODRIVER = $previousAudio
}
