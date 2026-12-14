param([switch] $InstalledProfiles)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$directory = Join-Path $root 'input'
$files = @(& (Join-Path $root 'tools\Get-MotionFiles.ps1'))
$manifest = Get-Content -LiteralPath (Join-Path $directory 'actions.json') -Raw | ConvertFrom-Json
$optional = 'previous','next','recenter','leftstick','rightstick','menutap' | ForEach-Object { "/actions/game/in/$_" }
$actions = @('move','turn','confirm','menu','back' | ForEach-Object { "/actions/game/in/$_" }) + $optional
if (Compare-Object $actions $manifest.actions.name -CaseSensitive) { throw 'Unexpected logical actions' }
if (Compare-Object $optional @($manifest.actions | Where-Object requirement -ceq 'optional').name -CaseSensitive) {
    throw 'Unexpected optional actions'
}
$profiles = @{
    playstation_vr2_sense = 'playstation_vr2_sense_controller'
    oculus_touch = 'oculus\resources\input\touch'
    knuckles = 'indexcontroller\resources\input\index_controller'
    frame_controller = 'frame_controller\resources\input\frame_controller'
    vive_controller = 'htc\resources\input\vive_controller'
    pico_controller = 'vrlink\resources\input\pico_controller'
    vive_focus3_controller = 'vrlink\resources\input\vive_focus3_controller'
    vive_cosmos_controller = 'cosmos'
    holographic_controller = 'holographic'
}
if (Compare-Object @($profiles.Keys) $manifest.default_bindings.controller_type -CaseSensitive) { throw 'Unexpected controller types' }
$senseButtons = @{
    '/user/hand/left/input/left_stick' = 'leftstick'
    '/user/hand/right/input/right_stick' = 'rightstick'
    '/user/hand/right/input/options' = 'menutap'
    '/user/hand/right/input/circle' = 'menu'
    '/user/hand/left/input/triangle' = 'back'
    '/user/hand/right/input/cross' = 'confirm'
}
foreach ($type in $profiles.Keys) {
    $binding = Get-Content -LiteralPath "$directory\bindings_$type.json" -Raw | ConvertFrom-Json
    $sources = $binding.bindings.'/actions/game'.sources
    if ($type -eq 'playstation_vr2_sense') {
        if (Compare-Object @($senseButtons.Keys) $sources.path -CaseSensitive) { throw 'Unexpected Sense sources' }
        foreach ($source in $sources) {
            if ($source.inputs.click.output -cne ('/actions/game/in/' + $senseButtons[$source.path])) {
                throw "Unexpected Sense binding for $($source.path)"
            }
        }
    } else {
        $clicks = $sources.inputs.click.output
        foreach ($action in 'menu','previous','next','recenter') {
            if ("/actions/game/in/$action" -cnotin $clicks) { throw "$type needs its direct $action binding" }
        }
        if ($type -eq 'vive_controller' -and '/actions/game/in/recenter' -cnotin
            ($sources | Where-Object path -ceq '/user/hand/left/input/application_menu').inputs.click.output) {
            throw 'Vive wands need a recenter fallback without thumbsticks'
        }
    }
}
Write-Output "Validated localized actions and complete bindings in $($files.Count) JSON files."
if (!$InstalledProfiles) { return }

# Optional developer check. Never register drivers or write into SteamVR.
$registry = Get-Content -LiteralPath "$env:LOCALAPPDATA\openvr\openvrpaths.vrpath" -Raw | ConvertFrom-Json
$runtime = $registry.runtime[0]
foreach ($type in $profiles.Keys) {
    $stem = $profiles[$type]
    $binding = Get-Content -LiteralPath "$directory\bindings_$type.json" -Raw | ConvertFrom-Json
    $useHomeBinding = $stem -in 'cosmos','holographic'
    if ($useHomeBinding) {
        $path = "$runtime\tools\steamvr_environments\game\steamtours\cfg\bindings_$stem.json"
    } elseif ($type -eq 'playstation_vr2_sense') {
        $path = $registry.external_drivers | ForEach-Object { "$_\resources\input\${stem}_profile.json" } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    } else {
        $path = "$runtime\drivers\${stem}_profile.json"
    }
    $reference = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    if ($reference.controller_type -cne $type) { throw "Wrong reference for $type" }
    foreach ($source in $binding.bindings.'/actions/game'.sources) {
        $source.path -cmatch '^/user/hand/(left|right)(/input/.+)$' | Out-Null
        $side = $Matches[1]
        $key = $Matches[2]
        foreach ($component in $source.inputs.psobject.Properties.Name) {
            if ($useHomeBinding) {
                $match = $reference.bindings.psobject.Properties.Value.sources | Where-Object {
                    $_.path -ceq $source.path -and $_.mode -ceq $source.mode -and $_.inputs.$component
                }
            } else {
                $entry = $reference.input_source.$key
                $match = $entry -and (!$entry.side -or $entry.side -ceq $side) -and
                    ($entry.type -ceq $source.mode -or ($entry.type -eq 'trigger' -and $source.mode -eq 'button')) -and
                    ($component -eq 'position' -or $entry.click)
            }
            if (!$match) { throw "Unsupported $type $($source.path) $($source.mode) $component" }
        }
    }
    Write-Output "Matched $type against $(Split-Path -Leaf $path)."
}
