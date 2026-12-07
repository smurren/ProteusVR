param(
    [ValidateRange(1, 60)]
    [int] $TimeoutSeconds = 20,
    [switch] $CompareOnFailure,
    [switch] $Background,
    [switch] $CompareAppTypes,
    [switch] $EnvironmentOnly,
    [switch] $ValveWrapper
)

$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'local\openvr-probe'
$exeName = 'ProteusVR.OpenVrProbe.exe'
$modeCount = @($Background, $EnvironmentOnly, $ValveWrapper).Where({ $_.IsPresent }).Count
if ($modeCount -gt 1 -or ($CompareAppTypes -and ($modeCount -gt 0 -or $CompareOnFailure)) -or
    ($EnvironmentOnly -and $CompareOnFailure)) {
    throw 'Choose one diagnostic mode. -CompareAppTypes uses the pinned x86 loader for scene and background.'
}
$mode = if ($EnvironmentOnly) { '--environment-only' }
    elseif ($ValveWrapper) { '--valve-init-only' }
    elseif ($Background) { '--runtime-probe' }
    else { '--init-only' }
if (!(Test-Path -LiteralPath (Join-Path $out $exeName) -PathType Leaf)) {
    throw 'Build the OpenVR probe first with .\build-openvr.ps1.'
}

$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss-fff')
$report = Join-Path $out "diagnostics\$stamp-$PID"
New-Item -ItemType Directory -Path $report -Force | Out-Null
$summary = Join-Path $report 'summary.txt'

function Invoke-InitProbe($directory, $label, $mode) {
    $exe = Join-Path $directory $exeName
    $stdout = Join-Path $report "$label.stdout.txt"
    $stderr = Join-Path $report "$label.stderr.txt"
    $hash = (Get-FileHash -LiteralPath (Join-Path $directory 'openvr_api.dll')).Hash
    $launch = New-Object Diagnostics.ProcessStartInfo($exe, $mode)
    $launch.UseShellExecute = $false
    $launch.CreateNoWindow = $true
    $launch.RedirectStandardOutput = $true
    $launch.RedirectStandardError = $true
    $startedUtc = [DateTime]::UtcNow
    $process = [Diagnostics.Process]::Start($launch)
    $outputTask = $process.StandardOutput.ReadToEndAsync()
    $errorTask = $process.StandardError.ReadToEndAsync()
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        if ($process.WaitForExit(1000 * $TimeoutSeconds)) {
            $result = $process.ExitCode
        }
        else {
            $result = 124
        }
    }
    finally {
        try {
            if (!$process.HasExited) {
                try { $process.Kill() }
                catch [InvalidOperationException] { if (!$process.HasExited) { throw } }
                if (!$process.WaitForExit(5000)) { throw "Could not stop diagnostic PID $($process.Id)." }
            }
            if ($outputTask.Wait(2000)) { Set-Content -LiteralPath $stdout -Value $outputTask.Result -Encoding UTF8 }
            if ($errorTask.Wait(2000)) { Set-Content -LiteralPath $stderr -Value $errorTask.Result -Encoding UTF8 }
        }
        finally { $process.Dispose() }
    }
    $appLog = Join-Path $directory 'OpenVrInit.log'
    if ((Test-Path -LiteralPath $appLog) -and (Get-Item -LiteralPath $appLog).LastWriteTimeUtc -ge $startedUtc) {
        Copy-Item -LiteralPath $appLog -Destination (Join-Path $report "$label.init.log")
    }
    $outcome = if ($result -eq 124) { 'timed out and stopped' } else { "exit $result" }
    $line = "$label $mode, $outcome after $([math]::Round($watch.Elapsed.TotalSeconds, 2)) s, loader SHA-256 $hash"
    Add-Content -LiteralPath $summary -Value $line
    Write-Host $line
    foreach ($file in $stdout, $stderr) {
        if (Test-Path -LiteralPath $file) {
            Get-Content -LiteralPath $file | ForEach-Object { Write-Host $_ }
        }
    }
    return $result
}

try {
    $first = Invoke-InitProbe $out 'sdk-x86' $mode
    if ($first -ne 0 -and $CompareAppTypes) {
        $null = Invoke-InitProbe $out 'sdk-x86-background' '--runtime-probe'
    }
    if ($first -ne 0 -and $CompareOnFailure) {
        & (Join-Path $PSScriptRoot 'build-openvr.ps1') -RuntimeComparison |
            Tee-Object -FilePath (Join-Path $report 'comparison-build.txt') | Out-Host
        foreach ($platform in 'x86', 'x64') {
            $null = Invoke-InitProbe (Join-Path $out "installed-$platform") "installed-$platform" $mode
        }
    }
}
finally {
    Write-Host "Diagnostic report: $report"
}
