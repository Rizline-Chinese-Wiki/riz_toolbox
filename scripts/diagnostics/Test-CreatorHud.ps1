#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$Project)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $Project) { throw 'Select a fresh HUD project.' }
$source=$null
$prior=$env:RIZ_GAME
$env:RIZ_GAME=Join-Path $Project 'no-game'
function Read-HudPreview {
    $output=@(& dotnet $Cli dev $Project --offline --preview --once 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "HUD preview failed. $output" }
    if (Test-Path -LiteralPath $env:RIZ_GAME) { throw 'Offline preview touched the game directory.' }
    return $output -join [char]10
}
try {
    & dotnet $Cli new $Project --template hud --id studio.live
    if ($LASTEXITCODE) { throw 'HUD template creation failed.' }
    $name=Split-Path -Leaf $Project
    $metadata=Get-Content -LiteralPath "$Project/plugin.json" -Raw | ConvertFrom-Json
    $source=[IO.File]::ReadAllText("$Project/Plugin.cs")
    if ($metadata.id -cne 'studio.live' -or $metadata.entryType -cne "$name.Plugin" -or
        $metadata.entryAssembly -cne "$name.dll" -or !$metadata.reloadable -or
        $metadata.optionalCapabilities -cnotcontains 'riz.gameplay.clock' -or
        $metadata.requiredCapabilities -ccontains 'riz.gameplay.clock' -or
        !$source.Contains("namespace $name;") -or $source.Contains('studio.live') -or
        !(Test-Path -LiteralPath "$Project/$name.csproj")) { throw 'Invalid standalone HUD project.' }
    $text=Read-HudPreview
    foreach ($run in 1,2) {
        $offset=-1
        foreach ($key in 'HUD: Chart 12', 'GameplayHud/live Attached 3/3',
                     'pause: Chart 12', 'PauseMenu/summary Attached 3/3',
                     'resumed: Chart 16', 'GameplayHud/live Attached 3/3',
                     'result: (empty)', 'LOCAL: (empty)') {
            $offset=$text.IndexOf("[offline-$run] $key",$offset+1,[StringComparison]::Ordinal)
            if ($offset -lt 0) { throw "Missing or stale $key on run $run. $text" }
        }
    }
    if (!$text.Contains('Combo 6') -or !$text.Contains('Combo 9') -or !$text.Contains('Challenge') -or
        !$text.Contains('123,456') -or !$text.Contains('250,000') -or !$text.Contains('98.23%') -or
        [regex]::Matches($text,'GameplayHud/live Attached').Count -ne 4 -or
        [regex]::Matches($text,'PauseMenu/summary Attached').Count -ne 2 -or
        !$text.Contains('Completed 2 synthetic runs.') -or $text.Contains('unavailable')) {
        throw "HUD statistics or lifecycle mismatch. $text"
    }
    # Let Player allocate the shared lines. Check a rejected formatter separately.
    $valid=@'
        context.UI.AddHudSection("brief", _ => "a\nb");
        context.UI.AddHudSection("more", _ => "c");
        context.UI.AddHudSection("hidden", _ => null);
'@
    $invalidLine='        context.UI.AddPauseSection("invalid", _ => "<b>unsafe</b>");'
    $anchor='var pause = context.UI.AddPauseSection("summary", Format);'
    if (!$source.Contains($anchor)) { throw 'Update the HUD test insertion point.' }
    [IO.File]::WriteAllText("$Project/Plugin.cs",$source.Replace($anchor,$anchor+[char]10+$valid))
    $shared=Read-HudPreview
    foreach ($row in 'GameplayHud/live Attached 2/3','GameplayHud/brief Attached 1/2',
            'GameplayHud/more Attached 1/1','GameplayHud/hidden Hidden 0/0','PauseMenu/summary Attached 3/3') {
        if (!$shared.Contains($row)) { throw "Missing shared HUD status $row. $shared" }
    }
    [IO.File]::WriteAllText("$Project/Plugin.cs",$source.Replace($anchor,$anchor+[char]10+$invalidLine))
    & {
        # CI treats a nonzero native exit as a terminating error. This invocation
        # must return one, so check both the exit code and the surviving section.
        $PSNativeCommandUseErrorActionPreference=$false
        $invalid=(& dotnet $Cli dev $Project --offline --preview --once 2>&1) -join [char]10
        if ($LASTEXITCODE -eq 0 -or !$invalid.Contains('PauseMenu/invalid FormatFailed 0/0 InvalidArgument') -or
            !$invalid.Contains('PauseMenu/summary Attached 3/3')) { throw "Invalid text did not isolate its failure. $invalid" }
    }
    Write-Output 'PASS Creator HUD template, two runs, shared line limits, hidden and rejected text.'
} finally {
    if ($null -ne $source -and (Test-Path -LiteralPath "$Project/Plugin.cs")) {
        [IO.File]::WriteAllText("$Project/Plugin.cs",$source)
    }
    $env:RIZ_GAME=$prior
}
