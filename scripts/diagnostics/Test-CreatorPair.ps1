#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'CreatorWatch.Common.ps1')
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Select an empty destination for the paired SDK test.' }
$root=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$a=Join-Path $root 'CounterDemo'
$b=Join-Path $root 'SharedDemo'
$sentinel=Join-Path $root 'should not touch game'
foreach ($pair in @(@($a,'studio.counter'),@($b,'studio.shared'))) {
    & dotnet $Cli new $pair[0] --template hud --id $pair[1]
    if ($LASTEXITCODE) { throw 'Could not create a standalone preview mod.' }
}
function Assert-Refusal([string[]]$Options, [string]$Reason) {
    $PSNativeCommandUseErrorActionPreference=$false
    $log=(& dotnet $Cli dev $a @Options 2>&1) -join [char]10
    if ($LASTEXITCODE -ne 1 -or !$log.Contains($Reason) -or $log.Contains('Loaded SDK mod:')) {
        throw "Unexpected preview rejection. $log"
    }
}
function Assert-Pair([string]$Cycle,[string]$SharedLabel) {
    foreach ($line in 'Loaded SDK mod: studio.counter','Loaded SDK mod: studio.shared',
            'Completed 2 synthetic runs.','studio.shared GameplayHud/live Attached 3/3',
            'studio.counter GameplayHud/live Attached 1/3','studio.shared PauseMenu/summary Attached 3/3',
            'studio.counter PauseMenu/summary Attached 1/3') {
        if (!$Cycle.Contains($line)) { throw "Missing $line. $Cycle" }
    }
    foreach ($i in 1,2) {
        foreach ($row in "result: $SharedLabel   CCCCCCCCCCCCCCCCCCCC","LOCAL: $SharedLabel",
                 'studio.shared Result/timing Attached 1/1','studio.counter Result/timing Attached 1/1',
                 'studio.shared LocalResult/timing Attached 1/1','studio.counter LocalResult/timing OutOfSpace 0/1') {
            if (!$Cycle.Contains("[offline-$i] $row")) { throw "Run $i missing $row. $Cycle" }
        }
    }
    foreach ($id in 'studio.counter','studio.shared') {
        if ([regex]::Matches($Cycle,[regex]::Escape("$id GameplayHud/live Attached")).Count -ne 4 -or
            [regex]::Matches($Cycle,[regex]::Escape("$id PauseMenu/summary Attached")).Count -ne 2) {
            throw "Missing or duplicate HUD on $id. $Cycle"
        }
    }
}
$prior=$env:RIZ_GAME
$env:RIZ_GAME=$sentinel
$manifest=Join-Path $b 'plugin.json'
$initial=[IO.File]::ReadAllText($manifest)
try {
    Assert-Refusal @('--offline','--with',$b) 'Use --with'
    Assert-Refusal @('--offline','--preview','--with',$a,'--once') 'separate SDK project folders'
    [IO.File]::WriteAllText($manifest,$initial.Replace('studio.shared','studio.counter'))
    Assert-Refusal @('--offline','--preview','--with',$b,'--once') 'different mod IDs'
    [IO.File]::WriteAllText($manifest,$initial)

    # The alphabetically earlier mod consumes the other. Dependency order must
    # decide which formatter gets the first line, even with identical local IDs.
    $metadata=Get-Content "$a/plugin.json" -Raw | ConvertFrom-Json
    $metadata.dependencies=@([ordered]@{id='studio.shared'; minVersion='0.1.0'})
    [IO.File]::WriteAllText("$a/plugin.json",($metadata | ConvertTo-Json -Depth 6))
    $anchor='var live = context.UI.AddHudSection("live", Format);'
    foreach ($path in $a,$b) {
        $source=[IO.File]::ReadAllText("$path/Plugin.cs")
        if (!$source.Contains($anchor)) { throw 'Missing HUD insertion point.' }
        $label=if ($path -ceq $a) {'C'*20} else {'P'*20}
        $formatter='context.Results.AddSection("timing", _ => "'+$label+'");'
        [IO.File]::WriteAllText("$path/Plugin.cs",$source.Replace($anchor,$formatter+[char]10+'        '+$anchor))
    }
    $watcher=Start-CreatorWatch $Cli $a @('--offline','--preview','--with',$b) $sentinel
    $errors=$watcher.StandardError.ReadToEndAsync()
    try {
        $first=Read-CreatorCycle $watcher
        Assert-Pair $first ('P'*20)
        $source=[IO.File]::ReadAllText("$b/Plugin.cs")
        [IO.File]::WriteAllText("$b/Plugin.cs",$source.Replace(('P'*20),('S'*20)))
        $second=Read-CreatorCycle $watcher
        Assert-Pair $second ('S'*20)
        if ($second.Contains('P'*20)) { throw 'The old companion result was retained.' }
        [IO.File]::WriteAllText($manifest,$initial+' ')
        if (!$watcher.WaitForExit(45000) -or $watcher.ExitCode -ne 1 -or
            !$errors.Result.Contains('Manifest changed. Restart the watcher.')) {
            throw 'Changing the companion manifest must stop the watcher.'
        }
    } finally {
        if (!$watcher.HasExited) {
            [IO.File]::WriteAllText($manifest,$initial+'  ')
            if (!$watcher.WaitForExit(90000)) { throw 'The paired watcher did not stop after its manifest changed.' }
        }
        $watcher.Dispose()
    }
    foreach ($path in $a,$b) {
        if (@(Get-ChildItem -LiteralPath "$path/obj/riz-stage" -Force).Count) {
            throw "Preview retained an SDK build in $path"
        }
    }
    if (Test-Path -LiteralPath $sentinel) { throw 'The offline pair touched the game directory.' }
    Write-Output 'PASS Creator paired preview, dependencies, owner lines, both layouts, companion save and manifest stop.'
} finally {
    [IO.File]::WriteAllText($manifest,$initial)
    $env:RIZ_GAME=$prior
}
