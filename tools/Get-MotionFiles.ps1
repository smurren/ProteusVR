param([string] $Directory = (Join-Path $PSScriptRoot '..\input'))

# Return only manifest-referenced files. Never package local binding exports.
$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $Directory 'actions.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$set = '/actions/game'
$labels = $manifest.localization | Where-Object language_tag -eq 'en_US'
if ($manifest.action_sets.Count -ne 1 -or $manifest.action_sets[0].name -cne $set -or !$labels.$set) {
    throw 'Expected one localized game action set.'
}
$actions = @{}
$required = @()
foreach ($action in $manifest.actions) {
    $path = $action.name
    if ($actions.ContainsKey($path) -or !$labels.$path -or $path -cnotmatch '^/actions/game/in/[a-z]+$') {
        throw "Invalid or unlocalized action $path"
    }
    $actions[$path] = $action.type
    if ($action.requirement -cne 'optional') { $required += $path }
}

$prefix = "$set/in/"
$files = @('actions.json')
foreach ($binding in $manifest.default_bindings) {
    $type = $binding.controller_type
    $file = $binding.binding_url
    if ($type -cnotmatch '^[a-z0-9_]+$' -or $file -cne "bindings_$type.json" -or $files -contains $file) {
        throw "Invalid or duplicate binding $file"
    }
    $data = Get-Content -LiteralPath (Join-Path $Directory $file) -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($data.controller_type -cne $type) { throw "Wrong controller type in $file" }
    $covered = @{}
    foreach ($source in $data.bindings.$set.sources) {
        if ($source.path -cnotmatch '^/user/hand/(left|right)/input/[a-z0-9_]+$' -or
            $source.mode -cnotin 'button','trackpad','joystick') { throw "Invalid source in $file" }
        foreach ($component in $source.inputs.psobject.Properties) {
            $output = $component.Value.output
            $kind = if ($component.Name -ceq 'position' -and $source.mode -ne 'button') { 'vector2' }
                    elseif ($component.Name -ceq 'click') { 'boolean' }
                    else { throw "Invalid component in $file" }
            if ($actions[$output] -cne $kind -or $output -cnotin $actions.Keys) { throw "Invalid $output in $file" }
            if ($output -cin "${prefix}leftstick","${prefix}rightstick") {
                $side = if ($output -ceq "${prefix}leftstick") { 'left' } else { 'right' }
                if ($source.mode -cne 'joystick' -or $source.path -cnotlike "/user/hand/$side/input/*" -or
                    $component.Name -cne 'click' -or !$source.inputs.position) {
                    throw "Expected a $side joystick position and click in $file"
                }
            }
            $covered[$output] = $true
        }
    }
    $stickPages = $covered.ContainsKey("${prefix}leftstick") -and $covered.ContainsKey("${prefix}rightstick")
    $dedicatedPages = $covered.ContainsKey("${prefix}previous") -and $covered.ContainsKey("${prefix}next")
    if (($required | Where-Object { !$covered.ContainsKey($_) }) -or
        !($stickPages -or $dedicatedPages) -or !($stickPages -or $covered.ContainsKey("${prefix}recenter"))) {
        throw "Incomplete binding in $file"
    }
    $files += $file
}
$files
