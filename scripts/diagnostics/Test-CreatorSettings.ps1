#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Select a fresh location for the settings check.' }
$root=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$first=Join-Path $root 'OptionDemo'
$second=Join-Path $root 'OtherDemo'
$sentinel=Join-Path $root 'do not touch game'
$oldGame=$env:RIZ_GAME
$oldCache=$env:RIZ_CREATOR_CACHE

function Invoke-SettingPreview([string[]]$Options, [string[]]$Expect, [switch]$Reject) {
    $PSNativeCommandUseErrorActionPreference=$false
    $output=(& dotnet $Cli dev $first @Options 2>&1) -join [char]10
    $code=$LASTEXITCODE
    if (($Reject -and ($code -ne 1 -or $output.Contains('Completed 2 synthetic runs.'))) -or
        (!$Reject -and ($code -ne 0 -or !$output.Contains('Completed 2 synthetic runs.')))) {
        throw "Unexpected settings preview exit $code for $Options. $output"
    }
    foreach ($line in $Expect) {
        if (!$output.Contains($line)) { throw "Missing $line in $output" }
    }
    if (!$Reject) { $output.Split([char]10) | Where-Object {$_ -match '^\[settings\]|^\[offline-\d\] (result|LOCAL):'} }
}
try {
    $env:RIZ_GAME=$sentinel
    $env:RIZ_CREATOR_CACHE=Join-Path $root 'shared cache'
    foreach ($pair in @(@($first,'studio.options'),@($second,'studio.other'))) {
        $folder=$pair[0]
        & dotnet $Cli new $folder --template timing --id $pair[1]
        if ($LASTEXITCODE) { throw 'Could not create an independent SDK project.' }
        $manifest=Get-Content -LiteralPath "$folder/plugin.json" -Raw | ConvertFrom-Json -AsHashtable
        $manifest.optionalCapabilities=@('riz.mods.installed')
        [IO.File]::WriteAllText("$folder/plugin.json",($manifest | ConvertTo-Json -Depth 6))
        $file="$folder/Plugin.cs"
        $src=[IO.File]::ReadAllText($file)
        $start=$src.IndexOf('var registration = ctx.Results.AddSection(', [StringComparison]::Ordinal)
        $end=$src.IndexOf('if (!registration.Success)', [StringComparison]::Ordinal)
        if ($start -lt 0 -or $end -lt $start) { throw 'Timing template changed.' }
        $replacement=@'
var show = ctx.Settings.AddToggle("showTiming", "Show timing", true).Value!;
        var style = ctx.Settings.AddChoice("format", "Format", "long",
            new("long", "Long"), new("brief", "Brief")).Value!;
        var registration = ctx.Results.AddSection("timing", _ =>
            show.Value ? ctx.Id + "-" + style.Value : null);
'@
        [IO.File]::WriteAllText($file,$src.Substring(0,$start)+$replacement+[char]10+'        '+$src.Substring($end))
    }
    $preview=@('--offline','--preview','--once')
    Invoke-SettingPreview @('--offline','--setting','studio.options/format=brief') 'Use --setting only' -Reject
    Invoke-SettingPreview ($preview+@('--setting','studio.missing/format=brief')) 'Expected --setting' -Reject
    Invoke-SettingPreview ($preview+@('--setting','studio.options/format=../../file')) 'Expected --setting' -Reject
    if ((Test-Path "$first/obj") -or (Test-Path $env:RIZ_CREATOR_CACHE)) { throw 'Invalid requests reached restore.' }
    Invoke-SettingPreview ($preview+@('--setting','studio.options/showTiming=false')) @(
        '[settings] studio.options/showTiming=false','[offline-1] result: (empty)','[offline-2] LOCAL: (empty)')
    Invoke-SettingPreview ($preview+@('--with',$second,'--setting','studio.other/format=brief')) @(
        '[settings] studio.options/format=long [long (Long), brief (Brief)]','[settings] studio.other/format=brief',
        '[settings] studio.options/showTiming=true','[offline-1] result: studio.options-long','studio.other-brief')
    Invoke-SettingPreview $preview @('[settings] studio.options/showTiming=true',
        '[settings] studio.options/format=long','[offline-2] LOCAL: studio.options-long')
    Invoke-SettingPreview ($preview+@('--setting','studio.options/format=Brief')) 'Use an exact option ID' -Reject
    Invoke-SettingPreview ($preview+@('--setting','studio.options/showTiming=on')) 'Use true or false' -Reject
    Invoke-SettingPreview ($preview+@('--setting','studio.options/absent=true')) 'Unknown preview setting' -Reject
    $feeds=@(Get-ChildItem -LiteralPath $env:RIZ_CREATOR_CACHE -Directory -Force)
    $kit=Split-Path (Split-Path (Split-Path $Cli -Parent) -Parent) -Parent
    $hash=(Get-Content -LiteralPath "$kit/sdk/sdk-manifest.json" -Raw | ConvertFrom-Json).sha256.ToLowerInvariant()
    if ($feeds.Count -ne 1 -or $feeds[0].Name -cne "riz-feed-$($hash.Substring(0,12))") { throw 'Expected a single kit-specific restore cache.' }
    foreach ($folder in $first,$second) {
        $assets=Get-Content -LiteralPath "$folder/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        if ([IO.Path]::TrimEndingDirectorySeparator($assets.project.restore.packagesPath) -ine $feeds[0].FullName -or
            (Get-ChildItem -LiteralPath "$folder/obj" -Filter 'riz-feed-*' -Force) -or
            (Get-ChildItem -LiteralPath "$folder/obj/riz-stage" -Force)) { throw "Unexpected restore or stage in $folder" }
    }
    if (Test-Path -LiteralPath $sentinel) { throw 'Offline settings accessed the game directory.' }
    Write-Output 'PASS Creator settings, owner isolation, fresh defaults, six rejections and one shared SDK restore.'
} finally {
    $env:RIZ_GAME=$oldGame
    $env:RIZ_CREATOR_CACHE=$oldCache
}
