param(
    [Parameter(Mandatory = $true)] [string] $Archive,
    [Parameter(Mandatory = $true)] [string] $GameDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$zip = (Resolve-Path -LiteralPath $Archive).Path
$steamGame = (Resolve-Path -LiteralPath $GameDirectory).Path
$fixtures = Join-Path $root ('local\portable release smoke ' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -Path $fixtures -ItemType Directory | Out-Null

function Assert([bool] $Condition, [string] $Message) {
    if (!$Condition) { throw $Message }
}

function Expand-Fixture([string] $Name) {
    $destination = Join-Path $fixtures $Name
    Expand-Archive -LiteralPath $zip -DestinationPath $destination
    $destination
}

function Invoke-Launcher([string] $Directory, [string] $Arguments, [string] $Expected, [int] $ExitCode = 0) {
    $info = [Diagnostics.ProcessStartInfo]::new((Join-Path $Directory 'ProteusVR.exe'), $Arguments)
    $info.WorkingDirectory = $fixtures
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.EnvironmentVariables['SDL_AUDIODRIVER'] = 'dummy'
    $info.EnvironmentVariables['PROTEUSVR_MSAA'] = '2'
    $info.EnvironmentVariables['PROTEUSVR_SHARP_VEGETATION'] = '0'
    # The no-argument run reaches the real bootstrap and pinned OpenVR loader.
    # These process-only paths keep the test away from the installed runtime and headset.
    $info.EnvironmentVariables['VR_OVERRIDE'] = Join-Path $fixtures 'absent SteamVR'
    $info.EnvironmentVariables['VR_PATHREG_OVERRIDE'] = Join-Path $fixtures 'absent openvrpaths.vrpath'
    $process = [Diagnostics.Process]::Start($info)
    try {
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(45000)) {
            $process.Kill()
            throw "Portable launcher timed out in $Directory"
        }
        $combined = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        Assert ($process.ExitCode -eq $ExitCode -and $combined.Contains($Expected)) "Unexpected launcher result in ${Directory}: $combined"
        $combined
    }
    finally { $process.Dispose() }
}

function Check-Hashes([string] $Manifest, [string] $Directory) {
    $count = 0
    foreach ($line in Get-Content -LiteralPath $Manifest -Encoding UTF8) {
        $hash, $file = $line -split ' ', 2
        Assert ((Get-FileHash -LiteralPath (Join-Path $Directory $file)).Hash -ceq $hash) "Checksum mismatch: $file"
        $count++
    }
    $count
}

function Get-UserDataSnapshot {
    $documents = [Environment]::GetFolderPath([Environment+SpecialFolder]::MyDocuments)
    if (!$documents) { return 'no Documents path' }
    $data = Join-Path $documents 'Proteus'
    if (!(Test-Path -LiteralPath $data)) { return 'no Proteus data directory' }
    $items = @(Get-ChildItem -LiteralPath $data -Force -Recurse)
    $metadata = @(foreach ($item in $items | Sort-Object FullName) {
        $hash = if (!$item.PSIsContainer) { (Get-FileHash -LiteralPath $item.FullName).Hash }
        "$($item.FullName)|$($item.LastWriteTimeUtc.Ticks)|$hash"
    })
    $metadata -join "`n"
}

$before = Get-UserDataSnapshot
$auto = Expand-Fixture 'automatic Steam detection'
$archiveChecksum, $archiveName = (Get-Content -LiteralPath "$zip.sha256") -split ' ', 2
Assert ((Get-FileHash -LiteralPath $zip).Hash -ceq $archiveChecksum -and (Split-Path -Leaf $zip) -ceq $archiveName) 'Detached ZIP checksum failed.'
$expected = @('0Harmony.dll', 'LICENSE-OpenVR.txt', 'openvr_api.dll', 'ProteusVR.exe', 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll',
    'README.txt', 'SHA256SUMS.txt', 'supported-proteus.sha256', 'THIRD-PARTY-NOTICES.txt')
$motionFiles = @(& (Join-Path $root 'tools\Get-MotionFiles.ps1') -Directory $auto)
$expected += $motionFiles
$archiveLicense = Join-Path $auto 'LICENSE.txt'
if ((Split-Path -Leaf $zip) -notlike '*-test-windows.zip' -or (Test-Path -LiteralPath $archiveLicense -PathType Leaf)) {
    $expected += 'LICENSE.txt'
    $projectLicense = Join-Path $root 'LICENSE'
    Assert ((Get-FileHash -LiteralPath $archiveLicense).Hash -ceq (Get-FileHash -LiteralPath $projectLicense).Hash) 'Project license differs from source.'
    $noticeText = (Get-Content -LiteralPath (Join-Path $auto 'THIRD-PARTY-NOTICES.txt') -Raw -Encoding UTF8).Replace("`r`n", "`n")
    foreach ($name in 'LICENSE-xxHash.txt','LICENSE-LLVM-libcxx.txt','LICENSE-LLVM-libcxxabi.txt') {
        $terms = (Get-Content -LiteralPath (Join-Path $root "release\$name") -Raw -Encoding UTF8).Replace("`r`n", "`n").TrimEnd()
        Assert ($noticeText.Contains($terms)) "Missing complete dependency notice for $name."
    }
    Assert ($noticeText.Contains('Copyright (c) 2007-2010 Baptiste Lepilleur')) 'Missing bundled JsonCpp notice.'
}
Assert (!(Compare-Object $expected @(Get-ChildItem -LiteralPath $auto -Force -Name))) 'Unexpected ZIP contents.'
Assert ((Check-Hashes (Join-Path $auto 'SHA256SUMS.txt') $auto) -eq $expected.Count - 1) 'Incomplete ZIP checksums.'

# Check locally built PE32 binaries for debug metadata such as absolute PDB paths.
foreach ($name in 'ProteusVR.exe', 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll', '0Harmony.dll') {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $auto $name))
    $optionalHeader = [BitConverter]::ToInt32($bytes, 0x3c) + 24
    Assert ([BitConverter]::ToUInt16($bytes, $optionalHeader) -eq 0x10b) "Expected a PE32 optional header in $name."
    $debugDirectory = $optionalHeader + 96 + 6 * 8
    Assert ([BitConverter]::ToUInt64($bytes, $debugDirectory) -eq 0) "Unexpected PE debug directory in $name."
}

$stockManifest = Join-Path $auto 'supported-proteus.sha256'
Assert ((Check-Hashes $stockManifest $steamGame) -eq 783) 'Stock Steam installation is not the supported build.'

$space = & (Join-Path $auto 'ProteusVR.exe') --address-space
Assert ($LASTEXITCODE -eq 0 -and $space -match '0xFFFEFFFF') 'Extracted executable did not report the x86 LAA address range.'
$profile = Invoke-Launcher $auto '--check-release-profile' 'VR=True | scale=1 | headset title=True | profiling=False | render diagnostic=False'
Assert ($profile.Contains('SteamVR motion payload verified=True')) 'Prepared motion payload was not enabled.'
foreach ($setting in 'PROTEUSVR_MSAA=4', 'PROTEUSVR_SHARP_VEGETATION=1', 'PROTEUSVR_REUSE_PACKED_TILE_BATCHES=1',
    'PROTEUSVR_CURRENT_BODY_YAW=1', 'PROTEUSVR_FAST_TILE_BILLBOARDS=1', 'PROTEUSVR_VEGETATION_TILE_CATALOG=1') {
    Assert ($profile.Contains($setting)) "Missing effective release setting: $setting"
}
$game = Join-Path $auto 'Game'
Assert ((Check-Hashes $stockManifest $game) -eq 783) 'Prepared stock files do not match.'
$setup = Get-Content -LiteralPath (Join-Path $auto 'ProteusVR-Setup.log') -Raw
Assert ($setup.Contains("Preparing game from: $steamGame")) 'Automatic Steam detection did not select the expected installation.'
$preparedLauncher = Join-Path $game 'ProteusVR.exe'
foreach ($file in $motionFiles) {
    Assert ((Get-FileHash -LiteralPath (Join-Path $game $file)).Hash -eq
        (Get-FileHash -LiteralPath (Join-Path $root "input\$file")).Hash) "Prepared action file differs: $file"
}
Assert ((Get-FileHash -LiteralPath $preparedLauncher).Hash -eq (Get-FileHash -LiteralPath (Join-Path $auto 'ProteusVR.exe')).Hash) 'Prepared executable differs.'
$lastWrite = (Get-Item -LiteralPath $preparedLauncher).LastWriteTimeUtc
Invoke-Launcher $auto '--check-release-profile' 'PROTEUSVR_MSAA=4' | Out-Null
Assert ((Get-Item -LiteralPath $preparedLauncher).LastWriteTimeUtc -eq $lastWrite) 'The launcher unnecessarily recopied files.'
Assert ((Get-Content -LiteralPath (Join-Path $auto 'ProteusVR-Setup.log') -Raw).Contains('Reusing verified game copy:')) 'No reuse diagnostic.'
Invoke-Launcher $auto '' 'OpenVR initialization failed' | Out-Null
$bootstrapLog = Get-Content -LiteralPath (Join-Path $game 'ProteusVR.log') -Raw
$vrLog = Get-Content -LiteralPath (Join-Path $game 'ProteusVR-VR.log') -Raw
Assert ($bootstrapLog.Contains('Release profile | VR=True | scale=1 | headset title=True | profiling=False')) 'The no-argument launch did not select VR at scale 1.0.'
Assert ($bootstrapLog.Contains('SDL controller catalog configured.')) 'The prepared child did not configure the SDL controller catalog.'
Assert ($vrLog.Contains('Canopy orientation | Adaptive') -and $vrLog.Contains('VR_InitInternal2 (VRApplication_Scene)') -and
    !$vrLog.Contains('Loaded runtime module:')) 'The no-argument launch did not reach the guarded scene entry.'

$manual = Expand-Fixture 'manual path with spaces'
[IO.File]::WriteAllText((Join-Path $manual 'actions.json'), '{')
$partial = Join-Path $manual '.proteusvr-preparing'
New-Item -Path $partial -ItemType Directory | Out-Null
[IO.File]::WriteAllText((Join-Path $partial '.proteusvr-work'), 'ProteusVR preparation')
[IO.File]::WriteAllText((Join-Path $partial 'partial'), 'interrupted copy')
Invoke-Launcher $manual ('--prepare-only --game-dir "{0}" --mute' -f $game) 'Preparing your private Proteus copy' | Out-Null
Assert (!(Test-Path -LiteralPath $partial) -and !(Test-Path -LiteralPath (Join-Path $manual 'Game\partial'))) 'Interrupted staging data survived recovery.'
Assert ((Get-Content -LiteralPath (Join-Path $manual 'ProteusVR-Setup.log') -Raw).Contains('Removed interrupted temporary copy')) 'No interruption recovery diagnostic.'
Assert (!(Test-Path -LiteralPath (Join-Path $manual 'Game\actions.json'))) 'Damaged input manifest reached the child.'
Invoke-Launcher $manual '--check-release-profile' 'SteamVR motion payload verified=False' | Out-Null

$badSource = Join-Path $manual 'Game'
$failure = Expand-Fixture 'rejected files and removal'
$missingFile = Join-Path $badSource 'Tao.OpenGl.dll'
[IO.File]::Move($missingFile, "$missingFile.missing")
$manualArgs = '--prepare-only --game-dir "{0}" --mute' -f $badSource
Invoke-Launcher $failure $manualArgs 'File is missing:' 1 | Out-Null
Assert (!(Test-Path -LiteralPath (Join-Path $failure 'Game')) -and
    !(Test-Path -LiteralPath (Join-Path $failure '.proteusvr-preparing'))) 'A failed preparation published or retained a partial game.'
[IO.File]::Move("$missingFile.missing", $missingFile)
[IO.File]::WriteAllText((Join-Path $badSource 'Proteus.exe'), 'unsupported executable')
Invoke-Launcher $failure $manualArgs 'Expected Steam Proteus build 26897856' 1 | Out-Null
Assert (!(Test-Path -LiteralPath (Join-Path $failure 'Game'))) 'The launcher published an unsupported game.'
New-Item -Path (Join-Path $failure 'Game') -ItemType Directory | Out-Null
Invoke-Launcher $failure $manualArgs 'Game folder is incomplete' 1 | Out-Null

$contained = Expand-Fixture 'steamapps\refuse installation here'
Invoke-Launcher $contained '--prepare-only --mute' "outside Steam's steamapps" 1 | Out-Null
Assert (!(Test-Path -LiteralPath (Join-Path $contained 'ProteusVR-Setup.log'))) 'Launcher wrote inside a Steam directory.'
$blocked = Expand-Fixture 'blocked log path'
New-Item -Path (Join-Path $blocked 'ProteusVR-Setup.log') -ItemType Directory | Out-Null
Invoke-Launcher $blocked '--prepare-only --mute' 'writable folder' 1 | Out-Null

$sentinel = Join-Path $fixtures 'unrelated file.txt'
[IO.File]::WriteAllText($sentinel, 'keep')
$removal = (Resolve-Path -LiteralPath $manual).Path
Assert ($removal -ceq (Join-Path $fixtures 'manual path with spaces')) 'Unexpected removal path.'
Remove-Item -LiteralPath $removal -Recurse -Force
Assert (!(Test-Path -LiteralPath $removal) -and [IO.File]::ReadAllText($sentinel) -ceq 'keep') 'Portable removal affected unrelated files.'
Assert ((Check-Hashes $stockManifest $steamGame) -eq 783) 'Original Steam game integrity changed.'
Assert ((Get-UserDataSnapshot) -ceq $before) 'Existing Documents data changed during silent setup and removal.'

Write-Host 'Portable ZIP, Steam discovery, space-containing paths, release defaults, reuse, failure, recovery and removal passed.'
Write-Output $game
