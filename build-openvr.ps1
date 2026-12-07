param([switch] $Acquire, [switch] $RuntimeComparison, [switch] $VerifyOnly)

$ErrorActionPreference = 'Stop'
$pin = 'ae46a8dd0172580648c8922658a100439115d3eb'
$upstream = "https://raw.githubusercontent.com/ValveSoftware/openvr/$pin"
$sdk = Join-Path $PSScriptRoot 'local\deps\openvr'
$out = Join-Path $PSScriptRoot 'local\openvr-probe'
$inputs = [ordered]@{
    'headers/openvr_api.cs'      = '76320EA3D45B5F4E384895EC0DD48E27B61213F05F092D4213FB1BA76A83CC5C'
    'bin/win32/openvr_api.dll'   = '6FED734924B4B38FAA6417A6C711E3A78D1B162B1FD3042B7D9908EC8D41D2B5'
    'bin/win32/openvr_api.dll.sig' = '9FC1168C9AD923F1A8402763F195CF300492479886B504479443C57DB946BE71'
    'LICENSE'                   = 'F56FF606104D4EF18E617921A75C73AD73B5A1A1D70C69590C29DE16919E04AD'
}

if ($Acquire) { New-Item -ItemType Directory -Path $sdk -Force | Out-Null }
foreach ($relativePath in $inputs.Keys) {
    $file = Join-Path $sdk (Split-Path -Leaf $relativePath)
    if ($Acquire -and !(Test-Path -LiteralPath $file -PathType Leaf)) {
        & curl.exe --fail --silent --show-error --location --output "$file.partial" "$upstream/$relativePath"
        if ($LASTEXITCODE -ne 0) { throw "Acquisition failed for $relativePath." }
        if ((Get-FileHash -LiteralPath "$file.partial").Hash -ne $inputs[$relativePath]) {
            throw "Downloaded OpenVR hash mismatch for $relativePath."
        }
        Move-Item -LiteralPath "$file.partial" -Destination $file
    }
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Missing $relativePath. See docs/openvr.md for acquisition."
    }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $inputs[$relativePath]) {
        throw "OpenVR hash mismatch for $relativePath."
    }
}

$loader = Join-Path $sdk 'openvr_api.dll'
if ($Acquire) {
    $signature = Get-AuthenticodeSignature -LiteralPath $loader
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )CN=Valve Corp\.(,|$)') {
        throw "Valve loader signature check failed ($($signature.Status))."
    }
}
if ($VerifyOnly) { return }
$sdl = Join-Path $PSScriptRoot 'local\test\Proteus\SDL2.dll'
if (!(Test-Path -LiteralPath $sdl -PathType Leaf) -or
    (Get-FileHash -LiteralPath $sdl).Hash -ne 'A07C969C27B95B4F6D2D5CBF9BE9571C3F2365463E282C6708CC91D3DA272839') {
    throw 'Expected the verified SDL2.dll from the isolated Proteus copy. See docs/openvr.md.'
}

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'openvr') -Filter '*.cs' -File | Sort-Object Name |
    Select-Object -ExpandProperty FullName)
$sources += Join-Path $PSScriptRoot 'vr\StartupDeadline.cs'
$binding = Join-Path $sdk 'openvr_api.cs'
function Build-Probe($directory, $platform, $nativeLoader) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $exe = Join-Path $directory 'ProteusVR.OpenVrProbe.exe'
    & $compiler /nologo /noconfig /optimize+ "/platform:$platform" /target:exe /r:System.dll /r:System.Numerics.dll "/out:$exe" @sources $binding
    if ($LASTEXITCODE -ne 0) { throw "OpenVR probe build failed ($LASTEXITCODE)." }
    Copy-Item -LiteralPath $nativeLoader -Destination (Join-Path $directory 'openvr_api.dll')
    Write-Output "Built $exe"
}

Build-Probe $out x86 $loader
Copy-Item -LiteralPath $sdl -Destination $out
Copy-Item -LiteralPath (Join-Path $sdk 'LICENSE') -Destination (Join-Path $out 'LICENSE-OpenVR.txt')

if ($RuntimeComparison) {
    $registryPath = Join-Path $env:LOCALAPPDATA 'openvr\openvrpaths.vrpath'
    $registry = Get-Content -LiteralPath $registryPath -Raw | ConvertFrom-Json
    $runtime = @($registry.runtime)[0]
    if (!$runtime) { throw 'OpenVR path registry has no runtime entry.' }
    $platforms = @{ x86 = 'win32'; x64 = 'win64' }
    $machineIds = @{ x86 = 0x014c; x64 = 0x8664 }
    foreach ($platform in 'x86', 'x64') {
        $installed = Join-Path $runtime "bin\$($platforms[$platform])\openvr_api.dll"
        $signature = Get-AuthenticodeSignature -LiteralPath $installed
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )CN=Valve Corp\.(,|$)') {
            throw "Installed loader signature check failed ($($signature.Status)) for $installed."
        }
        $bytes = [IO.File]::ReadAllBytes($installed)
        $pe = [BitConverter]::ToInt32($bytes, 0x3c)
        if ([BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550 -or
            [BitConverter]::ToUInt16($bytes, $pe + 4) -ne $machineIds[$platform]) {
            throw "Unexpected PE architecture for $installed."
        }
        Write-Output "Installed Valve loader $platform, SHA-256 $((Get-FileHash -LiteralPath $installed).Hash), source $installed"
        Build-Probe (Join-Path $out "installed-$platform") $platform $installed
    }
}
