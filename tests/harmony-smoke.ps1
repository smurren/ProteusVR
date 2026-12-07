param(
    [Parameter(Mandatory = $true)]
    [string] $HarmonyPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$testDir = Join-Path $root 'local\harmony-smoke'
New-Item -ItemType Directory -Path $testDir -Force | Out-Null

$harmony = Join-Path $testDir '0Harmony.dll'
Copy-Item -LiteralPath $HarmonyPath -Destination $harmony
$test = Join-Path $testDir 'HarmonyStandIn.exe'
& $compiler /nologo /noconfig /warnaserror /optimize+ /platform:x86 /target:exe "/out:$test" "/reference:$harmony" (Join-Path $PSScriptRoot 'HarmonyStandIn.cs')
if ($LASTEXITCODE -ne 0) { throw "Harmony smoke test compilation failed ($LASTEXITCODE)." }

& $test
if ($LASTEXITCODE -ne 0) { throw "Harmony smoke test failed ($LASTEXITCODE)." }
