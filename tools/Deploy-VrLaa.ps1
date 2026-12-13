$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root 'local\test\Proteus'
$build = Join-Path $root 'local\build'
if (Get-Process -Name ProteusVR -ErrorAction SilentlyContinue) { throw 'Close the running ProteusVR instance first.' }
& (Join-Path $root 'build.ps1') -VR -LargeAddressAware

$files = 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll', '0Harmony.dll', 'openvr_api.dll', 'LICENSE-OpenVR.txt'
$files += @(& (Join-Path $PSScriptRoot 'Get-MotionFiles.ps1'))
Copy-Item -LiteralPath ($files | ForEach-Object { Join-Path $build $_ }) -Destination $game
Copy-Item -LiteralPath (Join-Path $build 'laa\ProteusVR.exe') -Destination $game
Write-Host "Deployed LAA to $game"
