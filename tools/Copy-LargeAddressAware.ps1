param(
    [Parameter(Mandatory = $true)] [string] $Source,
    [Parameter(Mandatory = $true)] [string] $Destination
)

$ErrorActionPreference = 'Stop'
# csc has no PE LAA switch. Operate on a copy of our freshly compiled output.
$bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Source).Path)
$pe = [BitConverter]::ToInt32($bytes, 0x3c)
if ([BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550 -or
    [BitConverter]::ToUInt16($bytes, $pe + 4) -ne 0x014c -or
    [BitConverter]::ToUInt16($bytes, $pe + 24) -ne 0x010b) {
    throw 'Expected a locally compiled x86 PE32 executable.'
}
$flags = [BitConverter]::ToUInt16($bytes, $pe + 22)
if ($flags -band 0x0020) { throw 'The normal executable already has the Large Address Aware bit.' }
[BitConverter]::GetBytes([uint16]($flags -bor 0x0020)).CopyTo($bytes, $pe + 22)
$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if ($destinationPath -eq (Resolve-Path -LiteralPath $Source).Path) { throw 'Use a distinct output path.' }
[IO.File]::WriteAllBytes($destinationPath, $bytes)
