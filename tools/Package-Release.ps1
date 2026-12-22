param(
    [Parameter(Mandatory = $true)] [string] $GameDirectory,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')] [string] $Version = '1.1.1',
    [switch] $ForTesting
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$encoding = [Text.UTF8Encoding]::new($false)
$stockHash = '19DE1FFEE5BD55744118AB518F14362A064287DB2D4E143BC8E0B30A41593911'
$harmonyHash = '02E21455EC54E7EF4EAC35E1843F088D134EF7C107CCF4B36BD9A112525DE196'
$harmonyRevision = 'b79f2f1ac971e5bc224cda3efedbbb4084efbfb6'
$openVrRevision = 'ae46a8dd0172580648c8922658a100439115d3eb'
$dependencies = Join-Path $root 'local\deps'
$harmony = Join-Path $dependencies 'Harmony'
$projectLicense = Join-Path $root 'LICENSE'
$hasProjectLicense = Test-Path -LiteralPath $projectLicense -PathType Leaf
$revision = git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the source revision.' }
$status = @(git -C $root status --porcelain)
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect the source worktree.' }
if (!$ForTesting) {
    $trackedLicense = git -C $root ls-files -- LICENSE
    if ($LASTEXITCODE -ne 0 -or $trackedLicense -cne 'LICENSE' -or $status.Count -ne 0 -or
        !$hasProjectLicense) {
        throw 'A public ZIP requires a clean checkout with an approved, tracked LICENSE file. Use -ForTesting for a private candidate.'
    }
}

function Assert-FileHash($Path, $Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unverified release input: $Path"
    }
}

# Enumerate the installed build read-only, without traversing reparse points.
function Get-StockFiles([string] $Directory) {
    foreach ($item in Get-ChildItem -LiteralPath $Directory -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unsupported stock path: $($item.FullName)" }
        if ($item.PSIsContainer) { Get-StockFiles $item.FullName }
        else { $item.FullName }
    }
}

function Get-PackageNotice([string] $Archive, [string] $Name) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        $entry = $zip.GetEntry($Name)
        if (!$entry) { throw "Missing dependency notice $Name in $Archive" }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $reader.ReadToEnd().TrimEnd() }
        finally { $reader.Dispose() }
    }
    finally { $zip.Dispose() }
}

function Get-VerifiedPackage([string] $Id, [string] $Version, [string] $ArchiveSha256) {
    $lower = $Id.ToLowerInvariant()
    $archive = Join-Path $dependencies "packages\$lower\$Version\$lower.$Version.nupkg"
    $pin = $locked.PSObject.Properties[$Id].Value
    if ($pin.resolved -ne $Version) {
        throw "Package does not match the pinned Harmony lock: $Id $Version"
    }
    Assert-FileHash $archive $ArchiveSha256
    $archive
}

$harmonyBuild = Join-Path $harmony 'Lib.Harmony\bin\Release\net48\0Harmony.dll'
$actualHarmonyRevision = git -C $harmony rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $actualHarmonyRevision -cne $harmonyRevision) {
    throw 'The pinned Harmony source checkout is missing or at the wrong revision. See docs/harmony.md.'
}
Assert-FileHash $harmonyBuild $harmonyHash
& (Join-Path $root 'build-openvr.ps1') -VerifyOnly

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$locked = (Get-Content -LiteralPath (Join-Path $root 'deps\Harmony.net48.lock.json') -Raw | ConvertFrom-Json).dependencies.'.NETFramework,Version=v4.8'
$iced = Get-VerifiedPackage 'MonoMod.Core' '1.3.6' '52BC588AE30703560A81A217874A864C2BBEB00996D2C5762EDEB7B7E3F40BDD'
$valueTuple = Get-VerifiedPackage 'System.ValueTuple' '4.5.0' '9E21FA9767D4E76BC0CEE065C1D40CC34384A114BFEC4D70E6C981168A926802'
Get-VerifiedPackage 'MonoMod.Utils' '25.0.14' '0BFA50B12AE705289E18E52A436EEC153EDC74BBBEC16CB38883F024FD9E9EF3' | Out-Null
Get-VerifiedPackage 'MonoMod.Backports' '1.1.2' 'A1785C9CCA34AC36437299A119585085AC7494579BF434F719F4A8A1EB0EA37F' | Out-Null
Get-VerifiedPackage 'MonoMod.ILHelpers' '1.1.0' 'B1EA044F97EAB32398F20EC37CDA4B407353754558DD4FF10A86050B852B38AC' | Out-Null
Get-VerifiedPackage 'Mono.Cecil' '0.11.6' 'D2A23832AAA948BA9A01ACC42B5726E34C5F995958F1B30D45C0E7C70B3A72D5' | Out-Null
$harmonyLicense = git -C $harmony show "${harmonyRevision}:LICENSE"
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the pinned Harmony license.' }
$mit = ($harmonyLicense -join "`r`n") -replace '(?s)^.*?(?=Permission is hereby granted)', ''
$additionalNotices = @('release/LICENSE-xxHash.txt', 'release/LICENSE-LLVM-libcxx.txt', 'release/LICENSE-LLVM-libcxxabi.txt')
$notices = @(
    "Harmony 2.4.3 (MIT)`r`n$($harmonyLicense -join "`r`n")"
    "MonoMod Core 1.3.6 (including its embedded Linux and macOS native exception helpers), Utils 25.0.14, Backports 1.1.2 and ILHelpers 1.1.0 (MIT)`r`nCopyright (c) 2015 - 2020 0x0ade`r`n`r`n$mit"
    ".NET library code incorporated into MonoMod.Backports (MIT)`r`nCopyright (c) .NET Foundation and Contributors`r`n`r`n$mit"
    "Iced 1.21.0, included in MonoMod.Core (MIT)`r`n$(Get-PackageNotice $iced 'LICENSE.txt')"
    "Mono.Cecil, Mdb, Pdb and Rocks 0.11.6 (MIT)`r`nCopyright (c) 2008 - 2015 Jb Evain`r`nCopyright (c) 2008 - 2011 Novell, Inc.`r`n`r`n$mit"
    "Additional Mono.Cecil, Mdb and Pdb code (MIT)`r`nCopyright (c) 2002, 2003 Ximian, Inc.`r`nCopyright (c) 2003 Motus Technologies Inc.`r`nCopyright (c) 2004-2006 Novell Inc.`r`nCopyright (c) 2012 Xamarin Inc`r`nCopyright (c) 2008 Juerg Billeter`r`n`r`n$mit"
    "Microsoft CCI PDB code included in Mono.Cecil.Pdb (MIT)`r`nCopyright (c) Microsoft. All rights reserved.`r`n`r`n$mit"
    "System.ValueTuple 4.5.0 (MIT)`r`n$(Get-PackageNotice $valueTuple 'LICENSE.TXT')"
    "System.ValueTuple 4.5.0 third-party notice`r`n$(Get-PackageNotice $valueTuple 'THIRD-PARTY-NOTICES.TXT')"
    "JsonCpp bundled in the OpenVR v2.5.1 loader (MIT alternative to public domain)`r`nCopyright (c) 2007-2010 Baptiste Lepilleur`r`n`r`n$mit"
    "Zig 0.14.1 runtime terms for the MonoMod Arm64 exception helper (MIT)`r`nCopyright (c) Zig contributors`r`n`r`n$mit"
    "LLVM libc++ and libc++abi bundled with Zig 0.14.1 and used by the MonoMod macOS Arm64 exception helper. Their complete notices are appended below."
)
foreach ($notice in $additionalNotices) {
    $notices += (Get-Content -LiteralPath (Join-Path $root $notice) -Raw -Encoding UTF8).TrimEnd()
}

$stock = (Resolve-Path -LiteralPath $GameDirectory).Path.TrimEnd('\')
for ($directory = [IO.DirectoryInfo]::new($stock); $directory; $directory = $directory.Parent) {
    if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unsupported stock folder: $directory" }
}
[string[]] $relativeFiles = @(Get-StockFiles $stock | ForEach-Object { $_.Substring($stock.Length + 1).Replace('\', '/') })
[Array]::Sort($relativeFiles, [StringComparer]::Ordinal)
$manifest = (@(foreach ($file in $relativeFiles) {
    "$( (Get-FileHash -LiteralPath (Join-Path $stock $file) -Algorithm SHA256).Hash) $file"
}) -join "`n") + "`n"
$sha = [Security.Cryptography.SHA256]::Create()
try { $manifestHash = [BitConverter]::ToString($sha.ComputeHash($encoding.GetBytes($manifest))).Replace('-', '') }
finally { $sha.Dispose() }
if ($manifestHash -cne $stockHash) {
    throw 'Unsupported stock contents. Use a clean Steam build 26897856 and verify the game in Steam.'
}

$label = "ProteusVR-$Version-windows"
if ($ForTesting) { $label = "ProteusVR-$Version-test-windows" }
$run = Join-Path $root ("local\release\{0}-{1}" -f $label, [Guid]::NewGuid().ToString('N').Substring(0, 8))
$build = Join-Path $run 'build'
$payload = Join-Path $run 'payload'
New-Item -Path $payload -ItemType Directory | Out-Null
$manifestFile = Join-Path $payload 'supported-proteus.sha256'
[IO.File]::WriteAllText($manifestFile, $manifest, $encoding)
& (Join-Path $root 'build.ps1') -VR -LargeAddressAware -PortableManifest $manifestFile -OutputDirectory $build -GameReferenceDirectory $stock | Out-Host

$runtime = @('ProteusVR.exe', 'ProteusVR.Mod.dll', 'ProteusVR.VR.dll', '0Harmony.dll', 'openvr_api.dll', 'LICENSE-OpenVR.txt')
$motionFiles = @(& (Join-Path $PSScriptRoot 'Get-MotionFiles.ps1'))
$runtime += $motionFiles
foreach ($file in $runtime) {
    $inputFile = if ($file -eq 'ProteusVR.exe') { Join-Path $build 'laa\ProteusVR.exe' } else { Join-Path $build $file }
    Copy-Item -LiteralPath $inputFile -Destination $payload
}
$launcher = Join-Path $payload 'ProteusVR.exe'
$peBytes = [IO.File]::ReadAllBytes($launcher)
$pe = [BitConverter]::ToInt32($peBytes, 0x3c)
if ([BitConverter]::ToUInt16($peBytes, $pe + 4) -ne 0x14c -or !($peBytes[$pe + 22] -band 0x20)) {
    throw 'Portable launcher must be x86 and Large Address Aware.'
}
Assert-FileHash (Join-Path $payload '0Harmony.dll') $harmonyHash
Assert-FileHash (Join-Path $payload 'openvr_api.dll') '6FED734924B4B38FAA6417A6C711E3A78D1B162B1FD3042B7D9908EC8D41D2B5'
Assert-FileHash (Join-Path $payload 'LICENSE-OpenVR.txt') 'F56FF606104D4EF18E617921A75C73AD73B5A1A1D70C69590C29DE16919E04AD'
$readme = Get-Content -LiteralPath (Join-Path $root 'release\README.txt') -Raw -Encoding UTF8
if ($ForTesting) { $readme = "Private validation build. Do not redistribute.`r`n`r`n" + $readme }
if ($hasProjectLicense) { Copy-Item -LiteralPath $projectLicense -Destination (Join-Path $payload 'LICENSE.txt') }
[IO.File]::WriteAllText((Join-Path $payload 'README.txt'), $readme, $encoding)
[IO.File]::WriteAllText((Join-Path $payload 'THIRD-PARTY-NOTICES.txt'), ($notices -join "`r`n`r`n") + "`r`n", $encoding)

$files = $runtime + @('README.txt', 'THIRD-PARTY-NOTICES.txt', 'supported-proteus.sha256')
if ($hasProjectLicense) { $files += 'LICENSE.txt' }
[string[]] $files = $files
[Array]::Sort($files, [StringComparer]::Ordinal)
$hashes = foreach ($file in $files) { "$( (Get-FileHash -LiteralPath (Join-Path $payload $file)).Hash) $file" }
[IO.File]::WriteAllLines((Join-Path $payload 'SHA256SUMS.txt'), [string[]] $hashes, $encoding)

$zipPath = Join-Path $run "$label.zip"
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files + 'SHA256SUMS.txt') {
        $entry = $zip.CreateEntry($file, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $inputStream = [IO.File]::OpenRead((Join-Path $payload $file))
        try {
            $entryStream = $entry.Open()
            try { $inputStream.CopyTo($entryStream) }
            finally { $entryStream.Dispose() }
        }
        finally { $inputStream.Dispose() }
    }
}
finally { $zip.Dispose() }
$zipHash = (Get-FileHash -LiteralPath $zipPath).Hash
[IO.File]::WriteAllText("$zipPath.sha256", "$zipHash $label.zip`n", $encoding)

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$inputs = @('build.ps1', 'build-openvr.ps1', 'tools/Package-Release.ps1', 'tools/Copy-LargeAddressAware.ps1',
    'deps/Harmony.net48.lock.json', 'deps/Harmony.NuGet.Config', 'release/README.txt') + $additionalNotices
if ($hasProjectLicense) { $inputs += 'LICENSE' }
$inputs += @(Get-ChildItem -LiteralPath (Join-Path $root 'src'), (Join-Path $root 'vr'), (Join-Path $root 'openvr') -Filter '*.cs' |
    ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') })
$inputs += 'tools/Get-MotionFiles.ps1'
$inputs += @($motionFiles | ForEach-Object { "input/$_" })
$inputHashes = [ordered]@{}
foreach ($file in $inputs | Sort-Object) { $inputHashes[$file] = (Get-FileHash -LiteralPath (Join-Path $root $file)).Hash }
$provenance = [ordered]@{
    version = $Version
    sourceRevision = $revision
    cleanCheckout = $status.Count -eq 0
    privateTest = [bool] $ForTesting
    sourceFilesSha256 = $inputHashes
    frameworkCompilerVersion = (Get-Item -LiteralPath $compiler).VersionInfo.FileVersion
    frameworkCompilerSha256 = (Get-FileHash -LiteralPath $compiler).Hash
    harmonyRevision = $harmonyRevision
    harmonySdk = '10.0.404'
    harmonyBinarySha256 = $harmonyHash
    openVrRevision = $openVrRevision
    supportedGameBuild = '26897856'
    stockManifestSha256 = $stockHash
    archiveSha256 = $zipHash
}
[IO.File]::WriteAllText("$zipPath.build.json", ($provenance | ConvertTo-Json -Depth 4), $encoding)
Write-Output $zipPath
