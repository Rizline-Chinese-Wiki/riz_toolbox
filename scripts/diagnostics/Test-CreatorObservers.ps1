#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory,
      [Parameter(Mandatory)][string]$BepDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $root) {throw 'Use a fresh output directory.'}
$null = New-Item -Path $root -ItemType Directory
$cli = Join-Path $KitDirectory 'tools/creator/riz.dll'
$observer = Join-Path $root 'Signal'
$sdk = Join-Path $root 'Companion'
$manifest = Join-Path $observer 'plugin.json'
$script:checks = 0
function Assert-ObserverCheck([bool]$Condition,[string]$Reason) {
    if (!$Condition) {throw $Reason}
    $script:checks++
}
function Invoke-ObserverProject([string[]]$Options,[string]$Expected,[switch]$Reject) {
    $PSNativeCommandUseErrorActionPreference = $false
    $lines = @(& dotnet $cli @Options 2>&1)
    $code = $LASTEXITCODE
    $text = $lines -join [Environment]::NewLine
    Assert-ObserverCheck ((($code -eq 0) -ne $Reject.IsPresent) -and $text.Contains($Expected)) "Unexpected exit $code for $Options. $text"
    return $text
}
$prior = $env:RIZ_GAME
try {
    $env:RIZ_GAME = Join-Path $root 'do not touch'
    $null = Invoke-ObserverProject @('new',$observer,'--template','be789','--id','creator.signal') 'Created'
    $null = Invoke-ObserverProject @('check',$observer) 'Manifest only.'
    $null = Invoke-ObserverProject @('check',$observer,'--from',$BepDirectory) 'Verified be.789'
    Assert-ObserverCheck (!(Test-Path "$observer/obj")) 'Checking a manifest must not run MSBuild.'
    $null = Invoke-ObserverProject @('install',$observer) 'Player installation' -Reject
    $null = Invoke-ObserverProject @('dev',$observer,'--from',$BepDirectory) 'Player installation' -Reject
    $null = Invoke-ObserverProject @('dev',$observer,'--offline','--game',$env:RIZ_GAME) 'Use --from with dev' -Reject
    $null = Invoke-ObserverProject @('build',$observer) 'Use --from' -Reject
    $null = Invoke-ObserverProject @('new',$sdk,'--template','mod','--id','creator.companion') 'Created'
    $null = Invoke-ObserverProject @('dev',$sdk,'--offline','--with',$observer) 'Only offline be.789' -Reject
    $old = [IO.File]::ReadAllText($manifest)
    foreach ($case in @(
        @{Before='"targetSteamBuildId": 27110683'; After='"targetSteamBuildId": 27110684'; Expected='Steam 27110683'},
        @{Before='"reloadable": false'; After='"reloadable": true'; Expected='isolated scoring'},
        @{Before='"nativeDependencies": []'; After='"nativeDependencies": ["Other.dll"]'; Expected='no native dependencies'},
        @{Before='"scorePolicy": "isolated"'; After='"scorePolicy": "normal"'; Expected='isolated scoring'},
        @{Before='"riz.observer.sessions"'; After='"missing.mod"'; Expected='missing.mod'},
        @{Before='"version": "1.0.0"'; After='"version": "1.0.0","version":"2.0.0"'; Expected='duplicate field'}
    )) {
        [IO.File]::WriteAllText($manifest, $old.Replace($case.Before,$case.After))
        $null = Invoke-ObserverProject @('check',$observer) $case.Expected -Reject
    }
    [IO.File]::WriteAllText($manifest,$old)
    $wrong = Join-Path $root 'wrong/BepInEx'
    $null = [IO.Directory]::CreateDirectory("$wrong/core")
    [IO.File]::WriteAllText("$wrong/core/BepInEx.Core.dll", 'wrong')
    $null = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$wrong) 'be.789 版本' -Reject
    Assert-ObserverCheck (!(Test-Path "$observer/obj")) 'Invalid sources must not start compilation.'

    # The same game data must reach both the loaded SDK package and the real BasePlugin.
    [IO.File]::WriteAllText("$sdk/Plugin.cs", @'
using RizToolbox.Sdk;
namespace Companion;
public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        ctx.Events.Subscribe<RunStarted>(start =>
        {
            var state = ctx.Game.GetSnapshot().Value!;
            if (state.RunId != start.RunId || state.SessionId != start.SessionId || !state.IsPlaying ||
                state.Revision != start.Revision || state.SceneGeneration != start.SceneGeneration)
                throw new InvalidOperationException("Mismatched snapshot");
            ctx.Log.Log(LogLevel.Info, "SDK started " + start.RunId);
        });
        ctx.Events.Subscribe<RunFinished>(end =>
            ctx.Log.Log(LogLevel.Info, $"SDK finished {end.RunId}: {end.Score}"));
    }
}
'@)
    $log = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory,'--with',$sdk) 'Completed 2 synthetic runs.'
    $restore = Get-Content -Raw -LiteralPath "$observer/obj/project.assets.json" | ConvertFrom-Json -AsHashtable
    $config = (Resolve-Path -LiteralPath "$KitDirectory/NuGet.Config").Path
    Assert-ObserverCheck ($restore.project.restore.configFilePaths -contains $config) 'Did not use the Creator package source mapping.'
    Assert-ObserverCheck ($restore.project.restore.sources.Contains('https://api.nuget.org/v3/index.json')) 'Cannot restore missing .NET reference packs.'
    foreach ($line in 'Loaded SDK mod: creator.companion','Settings loaded, ShowScore=False.',
            'Scene 1 InLevel','Scene 4 LevelList','My observer started offline-1','SDK started offline-1',
            'My observer finished offline-1: 400000','SDK finished offline-1: 400000',
            'My observer started offline-2','SDK started offline-2',
            'My observer finished offline-2: 800000','SDK finished offline-2: 800000') {
        Assert-ObserverCheck ([regex]::Matches($log,[regex]::Escape($line)).Count -eq 1) "Missing or repeated $line. $log"
    }
    $null = Invoke-ObserverProject @('build',$observer,'--from',$BepDirectory) 'Be789.Signal.dll'
    $pack = Join-Path $root 'packages'
    $null = Invoke-ObserverProject @('pack',$observer,'--from',$BepDirectory,'--output',$pack) 'development archive'
    $archive = Join-Path $pack 'creator.signal-1.0.0-be789.zip'
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        Assert-ObserverCheck ($zip.Entries.Count -eq 2 -and $null -ne $zip.GetEntry('creator.signal/plugin.json') -and
            $null -ne $zip.GetEntry('creator.signal/Be789.Signal.dll')) 'Observer ZIP should only contain the mod DLL and its manifest.'
    } finally { $zip.Dispose() }
    Assert-ObserverCheck (!(Test-Path $env:RIZ_GAME)) 'The offline command touched RIZ_GAME.'
    Assert-ObserverCheck (@(Get-ChildItem -LiteralPath "$observer/obj/riz-be789" -Filter 'BepInEx.Core.dll' -Recurse).Count -eq 0) 'Temporary vendor copy left in the project.'
    $config = Join-Path $observer 'obj/riz-be789/config/creator.signal.cfg'
    $contents = [IO.File]::ReadAllText($config)
    Assert-ObserverCheck ($contents.Contains('ShowRunId = true')) 'Missing isolated BepInEx configuration.'
    [IO.File]::WriteAllText($config,$contents.Replace('ShowRunId = true','ShowRunId = false'))
    $changed = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory) 'Completed 2 synthetic runs.'
    Assert-ObserverCheck (!$changed.Contains('My observer started offline-') -and
        [regex]::Matches($changed,'My observer started\.').Count -eq 2) 'The next session did not read the edited config.'
    $asset = Join-Path $observer 'Plugin.cs'
    $original = [IO.File]::ReadAllText($asset)
    $bad = $original.Replace('if (result.AssociatedWithObservedStart)', 'if (result.AssociatedWithObservedStart) throw new InvalidOperationException("test fault"); else')
    [IO.File]::WriteAllText($asset,$bad)
    $failed = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory) 'Observer callbacks failed (2)' -Reject
    Assert-ObserverCheck ($failed.Contains('Finished offline-2') -and !$failed.Contains('Completed 2 synthetic runs.')) 'Observer failure was not isolated.'
    Assert-ObserverCheck ([IO.File]::ReadAllText($config).Contains('ShowRunId = false')) 'Unsuccessful session overwrote config.'
    Write-Output "PASS Creator be.789 ($script:checks checks), real loader, 3 bundled observers + 1 authored observer + SDK companion, 2 synthetic runs"
} finally { $env:RIZ_GAME = $prior }
