param(
    [ValidateRange(0.25, 1.15)] [double] $Scale = 1.0,
    [string] $Notes = '',
    [switch] $ReuseVegetation,
    [switch] $ReuseTileBatches,
    [switch] $ReusePackedTileBatches,
    [switch] $CurrentBodyYaw,
    [switch] $FastTileBillboards,
    [switch] $TraceStalls,
    [switch] $VegetationTileCatalog,
    [ValidateSet(0, 2, 4)] [int] $MsaaSamples = 0,
    [string] $GameDirectory
)

$ErrorActionPreference = 'Stop'
if (([int]$ReuseVegetation.IsPresent + [int]$ReuseTileBatches.IsPresent + [int]$ReusePackedTileBatches.IsPresent) -gt 1) {
    throw 'Choose one renderer reuse mode.'
}
if ($FastTileBillboards -and !$ReusePackedTileBatches) {
    throw 'Fast tile billboards require -ReusePackedTileBatches.'
}
if ($VegetationTileCatalog -and !$FastTileBillboards) {
    throw 'The vegetation tile catalog requires -FastTileBillboards.'
}
$root = Split-Path -Parent $PSScriptRoot
$game = if ($GameDirectory) { (Resolve-Path -LiteralPath $GameDirectory).Path } else { Join-Path $root 'local\test\Proteus' }
$exe = Join-Path $game 'ProteusVR.exe'
$buildFiles = 'ProteusVR.exe', 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll', '0Harmony.dll', 'openvr_api.dll'
$paths = $buildFiles | ForEach-Object { Join-Path $game $_ }
$hashes = Get-FileHash -LiteralPath $paths -Algorithm SHA256
$image = [IO.File]::ReadAllBytes($exe)
$pe = [BitConverter]::ToInt32($image, 0x3c)
if (!($image[$pe + 22] -band 0x20)) { throw 'Deploy the LAA bootstrap to local/test/Proteus first. See docs/architecture.md.' }
if (Test-Path Env:PROTEUSVR_CANOPY_PITCH_STRENGTH) { throw 'Clear PROTEUSVR_CANOPY_PITCH_STRENGTH for the accepted baseline.' }
if (Test-Path Env:PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH) { throw 'Clear PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH for the accepted baseline.' }
if (Get-Process -Name ProteusVR -ErrorAction SilentlyContinue) { throw 'Close the running ProteusVR instance first.' }

$scaleText = $Scale.ToString('0.0###', [Globalization.CultureInfo]::InvariantCulture)
$options = '--vr', '--vr-profile', "--vr-scale=$scaleText"
$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss-fff')
$phase = if ($GameDirectory -or $Scale -gt 1.0 -or $MsaaSamples -ne 0) { 'phase7b' }
    elseif ($ReuseVegetation -or $ReuseTileBatches -or $ReusePackedTileBatches -or $CurrentBodyYaw -or $TraceStalls) { 'phase7a2' }
    else { 'phase7a1' }
$report = Join-Path $root "local\diagnostics\$phase\$stamp-$PID"
New-Item -ItemType Directory -Path $report | Out-Null
$head = git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Could not read the current source revision.' }
$status = @(git -C $root --no-optional-locks status --short)
if ($LASTEXITCODE -ne 0) { throw 'Could not read the source status.' }
$started = [DateTime]::UtcNow
$metadata = [ordered] @{
    startUtc = $started.ToString('o')
    sourceHeadAtLaunch = $head
    sourceStatusAtLaunch = $status
    command = $options
    largeAddressAware = $true
    targetHz = 120
    msaaSamplesRequested = $MsaaSamples
    sharpVegetationRequested = $env:PROTEUSVR_SHARP_VEGETATION -eq '1'
    sharpVegetationConfirmed = $false
    renderScaleRequested = $Scale
    effectiveEyeQuality = @()
    vegetationReuseRequested = $ReuseVegetation.IsPresent
    vegetationReuseConfirmed = $false
    tileBatchReuseRequested = $ReuseTileBatches.IsPresent
    tileBatchReuseConfirmed = $false
    packedTileBatchReuseRequested = $ReusePackedTileBatches.IsPresent
    packedTileBatchReuseConfirmed = $false
    currentBodyYawRequested = $CurrentBodyYaw.IsPresent
    currentBodyYawConfirmed = $false
    fastTileBillboardsRequested = $FastTileBillboards.IsPresent
    fastTileBillboardsConfirmed = $false
    vegetationTileCatalogRequested = $VegetationTileCatalog.IsPresent
    vegetationTileCatalogConfirmed = $false
    traceStallsRequested = $TraceStalls.IsPresent
    traceStallsConfirmed = $false
    notes = $Notes
    files = @($hashes | ForEach-Object { @{ file = Split-Path -Leaf $_.Path; sha256 = $_.Hash } })
    exitCode = $null
}
$exitCode = $null
$previousReuse = $env:PROTEUSVR_REUSE_VEGETATION
$previousTileReuse = $env:PROTEUSVR_REUSE_TILE_BATCHES
$previousPackedReuse = $env:PROTEUSVR_REUSE_PACKED_TILE_BATCHES
$previousBodyYaw = $env:PROTEUSVR_CURRENT_BODY_YAW
$previousFastBillboards = $env:PROTEUSVR_FAST_TILE_BILLBOARDS
$previousCatalog = $env:PROTEUSVR_VEGETATION_TILE_CATALOG
$previousTraceStalls = $env:PROTEUSVR_TRACE_STALLS
$previousMsaa = $env:PROTEUSVR_MSAA
Write-Host "Press Insert in focused island gameplay for each 20-second capture. Reports will be saved in $report"
try {
    $env:PROTEUSVR_MSAA = $MsaaSamples.ToString([Globalization.CultureInfo]::InvariantCulture)
    $env:PROTEUSVR_REUSE_VEGETATION = if ($ReuseVegetation) { '1' } else { $null }
    $env:PROTEUSVR_REUSE_TILE_BATCHES = if ($ReuseTileBatches) { '1' } else { $null }
    $env:PROTEUSVR_REUSE_PACKED_TILE_BATCHES = if ($ReusePackedTileBatches) { '1' } else { $null }
    $env:PROTEUSVR_CURRENT_BODY_YAW = if ($CurrentBodyYaw) { '1' } else { $null }
    $env:PROTEUSVR_FAST_TILE_BILLBOARDS = if ($FastTileBillboards) { '1' } else { $null }
    $env:PROTEUSVR_VEGETATION_TILE_CATALOG = if ($VegetationTileCatalog) { '1' } else { $null }
    $env:PROTEUSVR_TRACE_STALLS = if ($TraceStalls) { '1' } else { $null }
    $process = Start-Process -FilePath $exe -ArgumentList $options -WorkingDirectory $game -PassThru
    try {
        $process.WaitForExit()
        $exitCode = $process.ExitCode
    }
    finally { $process.Dispose() }
}
finally {
    $env:PROTEUSVR_MSAA = $previousMsaa
    $env:PROTEUSVR_REUSE_VEGETATION = $previousReuse
    $env:PROTEUSVR_REUSE_TILE_BATCHES = $previousTileReuse
    $env:PROTEUSVR_REUSE_PACKED_TILE_BATCHES = $previousPackedReuse
    $env:PROTEUSVR_CURRENT_BODY_YAW = $previousBodyYaw
    $env:PROTEUSVR_FAST_TILE_BILLBOARDS = $previousFastBillboards
    $env:PROTEUSVR_VEGETATION_TILE_CATALOG = $previousCatalog
    $env:PROTEUSVR_TRACE_STALLS = $previousTraceStalls
    $metadata.exitCode = $exitCode
    foreach ($name in 'ProteusVR.log', 'ProteusVR-VR.log') {
        $path = Join-Path $game $name
        if ((Test-Path -LiteralPath $path -PathType Leaf) -and (Get-Item -LiteralPath $path).LastWriteTimeUtc -ge $started) {
            Copy-Item -LiteralPath $path -Destination $report
        }
    }
    $vrLog = Join-Path $report 'ProteusVR-VR.log'
    $metadata.vegetationReuseConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch 'Vegetation reuse enabled: True' -Quiet)
    $metadata.tileBatchReuseConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch -CaseSensitive 'Tile batch reuse enabled: True' -Quiet)
    $metadata.packedTileBatchReuseConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch 'Packed tile batch reuse enabled: True' -Quiet)
    $metadata.currentBodyYawConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch 'Current body yaw enabled: True' -Quiet)
    $metadata.fastTileBillboardsConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch 'Fast tile billboards enabled: True' -Quiet)
    $metadata.vegetationTileCatalogConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -Pattern 'Vegetation tile catalog totals \| builds=\d+ \| passes=[1-9]\d*\s*$' -Quiet)
    $metadata.traceStallsConfirmed = (Test-Path -LiteralPath $vrLog) -and
        [bool](Select-String -LiteralPath $vrLog -SimpleMatch 'Session stall trace enabled: True' -Quiet)
    if (Test-Path -LiteralPath $vrLog) {
        $metadata.sharpVegetationConfirmed = [bool](Select-String -LiteralPath $vrLog -Pattern 'Vegetation AA \| verified both eyes \| method=sharp sample mask \| framebuffer samples=4' -Quiet)
        $metadata.effectiveEyeQuality = @(Select-String -LiteralPath $vrLog -Pattern 'VR eye quality \| (.*)$' |
            ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -Unique)
    }
    $metadata | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $report 'run.json') -Encoding UTF8
    if (Test-Path -LiteralPath $vrLog) {
        $summary = Select-String -LiteralPath $vrLog -Pattern 'Benchmark |Memory (benchmark |after generation, before first island eye draw|after eye allocation|before shutdown and graphics release)|Stock generation inputs|Complete RGBA8|VR eye quality|MSAA .*unavailable|Supersampled eye targets unavailable|Game OpenGL:|DisplayFrequency|Title presentation:|Vegetation reuse|Tile batch reuse|Current body yaw enabled:|Fast tile billboards|Vegetation tile catalog|Session stall|Vegetation AA \||Adaptive canopy \|'
        $summary.Line | Set-Content -LiteralPath (Join-Path $report 'benchmark.txt') -Encoding UTF8
        $rows = foreach ($record in $summary) {
            if ($record.Line -match 'Benchmark result \| (.*)$') {
                $fields = [ordered] @{}
                foreach ($item in ($Matches[1] -split ' \| ')) {
                    $key, $value = $item -split '=', 2
                    $fields[$key] = $value
                }
                [pscustomobject] $fields
            }
        }
        if ($rows) {
            $rows | Export-Csv -LiteralPath (Join-Path $report 'windows.csv') -NoTypeInformation -Encoding UTF8
            $rows | Format-Table id, status, pairsHz, p50Ms, p95Ms, p99Ms, maxMs | Out-Host
        }
        else {
            Write-Warning 'No completed benchmark windows were found. Check the archived log for ignored or aborted captures.'
        }
    }
    Write-Host "Benchmark archive: $report"
}
if ($exitCode -ne 0) { throw "ProteusVR exited with code $exitCode. See the archived logs." }
if ($ReuseVegetation -and !$metadata.vegetationReuseConfirmed) {
    throw 'The archived log did not confirm vegetation reuse. Deploy the Phase 7A.2 build and retry.'
}
if ($ReuseTileBatches -and !$metadata.tileBatchReuseConfirmed) {
    throw 'The archived log did not confirm tile batch reuse. Deploy the current Phase 7A.2 build and retry.'
}
if ($ReusePackedTileBatches -and !$metadata.packedTileBatchReuseConfirmed) {
    throw 'The archived log did not confirm packed tile batch reuse. Deploy the current Phase 7A build and retry.'
}
if ($CurrentBodyYaw -and !$metadata.currentBodyYawConfirmed) {
    throw 'The archived log did not confirm current body yaw. Deploy the current Phase 7A build and retry.'
}
if ($FastTileBillboards -and !$metadata.fastTileBillboardsConfirmed) {
    throw 'The archived log did not confirm fast tile billboards. Deploy the current Phase 7A build and retry.'
}
if ($VegetationTileCatalog -and !$metadata.vegetationTileCatalogConfirmed) {
    throw 'The archived log did not record a vegetation tile catalog pass.'
}
if ($TraceStalls -and !$metadata.traceStallsConfirmed) {
    throw 'The archived log did not confirm the session stall trace. Deploy the current Phase 7A build and retry.'
}
