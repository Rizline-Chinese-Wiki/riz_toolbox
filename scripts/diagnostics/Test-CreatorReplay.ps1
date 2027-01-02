#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$KitDirectory,
    [Parameter(Mandatory)][string]$BepDirectory,
    [Parameter(Mandatory)][string]$ObserverPackage,
    [Parameter(Mandatory)][string]$CompanionProject,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
$root = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$cli = Join-Path $KitDirectory 'tools/creator/riz.dll'
$log = [IO.Directory]::CreateDirectory((Join-Path $root 'saved session')).FullName
$first = Join-Path $log 'events-000001.jsonl'
$last = Join-Path $log 'events-000002.jsonl'
$header = Join-Path $log 'session.json'
$timing = Join-Path $root 'Timing'
$oldGame = $env:RIZ_GAME
$script:checked = 0
function Invoke-RecordedCheck([string[]]$Command, [string[]]$Expected, [switch]$Reject) {
    $PSNativeCommandUseErrorActionPreference = $false
    $lines = @(& dotnet $cli @Command 2>&1)
    $exit = $LASTEXITCODE
    $text = $lines -join [Environment]::NewLine
    if (($exit -eq 0) -eq $Reject.IsPresent -or $text.Contains('synthetic runs') -or
        $text.Contains('do-not-forward') -or ($Reject -and $text -match 'Loaded be\.789|Loaded SDK mod|My observer started|Replayed ')) {
        throw "Unexpected replay exit $exit for $Command. $text"
    }
    foreach ($part in $Expected) {
        if (!$text.Contains($part)) { throw "Missing $part. $text" }
    }
    $script:checked++
    return $text
}

try {
    $env:RIZ_GAME = Join-Path $root 'unused game'
    $session = 'sample-diagnostics'
    $gameplay = '1' * 32
    $a = '2' * 32
    $b = '3' * 32
    $chart = 'local/song-easy'
    $rows = [Collections.Generic.List[string]]::new()
    function Add-Record([string]$Key, [string]$Value, [long]$Scene, [string]$Run = '') {
        $context = @{sceneGeneration=$Scene}
        if ($Run) { $context.runId = $Run }
        $event = @{schemaVersion=1;sessionId=$session;sequence=1+$rows.Count;level='Info';eventCode=$Key;context=$context}
        $event.message = if ($Key -eq 'log') { $Value } else { "Observed game event " + $Key + ": " + $Value }
        $rows.Add(($event | ConvertTo-Json -Depth 5 -Compress))
    }
    [IO.File]::WriteAllText($header, (@{schemaVersion=1;sessionId=$session} | ConvertTo-Json -Compress))
    Add-Record 'log' "RizToolbox 0.4.0 starting; adapter profile steam-27110683; diagnostic session $session." 0
    Add-Record 'game.scene.changed' "GameSceneChanged { PreviousScene = LevelList, Scene = Level, SessionId = $gameplay, Revision = 8, SceneGeneration = 4 }" 4
    Add-Record 'game.run.started' "RunStarted { RunId = $a, ChartId = $chart, SessionId = $gameplay, Revision = 11, SceneGeneration = 4 }" 4 $a
    Add-Record 'log' 'do-not-forward' 4
    Add-Record 'game.run.finished' "RunFinished { RunId = $a, ChartId = $chart, Score = 345678, RawCompletion = 0.35, Perfect = 12, MaxPerfect = 4, Bad = 2, Miss = 1, Crashed = False, Skipped = False, SessionId = $gameplay, Revision = 16, SceneGeneration = 4, Timing = ResultTiming { Fast = 5, Late = 3 }, AssociatedWithObservedStart = True, EndReason = Completed }" 4 $a
    Add-Record 'game.scene.changed' "GameSceneChanged { PreviousScene = Level, Scene = RizToolbox.LocalRetry, SessionId = $gameplay, Revision = 17, SceneGeneration = 5 }" 5
    Add-Record 'game.scene.changed' "GameSceneChanged { PreviousScene = RizToolbox.LocalRetry, Scene = Level, SessionId = $gameplay, Revision = 18, SceneGeneration = 6 }" 6
    Add-Record 'game.run.started' "RunStarted { RunId = $b, ChartId = , SessionId = $gameplay, Revision = 21, SceneGeneration = 6 }" 6 $b
    Add-Record 'game.run.finished' "RunFinished { RunId = $b, ChartId = , Score = 98765, RawCompletion = 0.1, Perfect = 1, MaxPerfect = 0, Bad = 3, Miss = 2, Crashed = True, Skipped = False, SessionId = $gameplay, Revision = 26, SceneGeneration = 6, Timing = , AssociatedWithObservedStart = True, EndReason = Failed }" 6 $b
    Add-Record 'game.scene.changed' "GameSceneChanged { PreviousScene = Level, Scene = LevelList, SessionId = $gameplay, Revision = 27, SceneGeneration = 7 }" 7
    [IO.File]::WriteAllLines($first, [string[]]$rows[0..3])
    [IO.File]::WriteAllLines($last, [string[]]$rows[4..9])
    $before = (Get-FileHash $first,$last,$header).Hash -join '/'
    $run = @('dev',$ObserverPackage,'--offline','--from',$BepDirectory,'--replay',$log)
    $done = 'Replayed 8 events, 2 starts and 2 results.'
    $result = Invoke-RecordedCheck ($run + @('--with',$CompanionProject)) @($done,
        'Scene 5 RizToolbox.LocalRetry', "My observer started $a", "My observer finished ${b}: 98765",
        "My observer timing ${a}: Fast 5, Late 3", "My observer timing ${b}: unavailable",
        "SDK finished ${a}: 345678", "SDK started $b")
    if ([regex]::Matches($result, 'My observer started ').Count -ne 2 -or
        [regex]::Matches($result, 'My observer timing ').Count -ne 2) {throw 'Unexpected event repetition.'}
    $null = Invoke-RecordedCheck @('new',$timing,'--template','timing','--id','studio.recorded') 'Created'
    $null = Invoke-RecordedCheck @('dev',$timing,'--offline','--preview','--replay',$log,'--once') @($done,'Fast 5    Late 3','本局未采集到判定数据')
    $null = Invoke-RecordedCheck @('dev',$timing,'--game',$env:RIZ_GAME,'--replay',$log) 'Use --replay only' -Reject
    if ($before -cne ((Get-FileHash $first,$last,$header).Hash -join '/')) {throw 'Modified input logs.'}

    # Ignore an unlinked result even with timing. Preserve an explicit zero on the next run.
    $clean = [IO.File]::ReadAllText($last)
    $unlinked = $rows[4] | ConvertFrom-Json -AsHashtable
    [void]$unlinked.context.Remove('runId')
    $unlinked.message = $unlinked.message.Replace("RunId = $a,", 'RunId = ,').Replace('AssociatedWithObservedStart = True', 'AssociatedWithObservedStart = False')
    $variant = $clean.Replace($rows[4], ($unlinked | ConvertTo-Json -Depth 5 -Compress))
    [IO.File]::WriteAllText($last,$variant.Replace('Timing = ,','Timing = ResultTiming { Fast = 0, Late = 0 },'))
    $single = Invoke-RecordedCheck $run @($done,"My observer finished ${b}: 98765","My observer timing ${b}: Fast 0, Late 0")
    if ([regex]::Matches($single,'My observer (?:finished|timing) ').Count -ne 2) {throw 'Reported an unlinked result.'}

    # Faults at the end of a recording must reject it before any author code runs.
    foreach ($case in @(
        @{before=$gameplay; after=('9'*32); expect='Mismatched game session'},
        @{before=$session; after='different'; expect='Mixed sessions'},
        @{before='Score = 98765'; after='other'; expect='truncated event'},
        @{before='EndReason = Failed'; after='EndReason = Completed'; expect='end reason'},
        @{before=$b; after=$a; expect='duplicate run ID'},
        @{before='AssociatedWithObservedStart = True'; after='AssociatedWithObservedStart = False'; expect='Result association'},
        @{before='SceneGeneration = 6'; after='SceneGeneration = 8'; expect='Mismatched game session'}
    )) {
        $bad = $clean.Replace($case.before,$case.after)
        if ($bad -ceq $clean) {throw 'Missing test mutation'}
        [IO.File]::WriteAllText($last,$bad)
        $null = Invoke-RecordedCheck $run $case.expect -Reject
    }
    # A missing transition must fail even when both copies of the generation agree.
    $gap = $clean.Replace('"sceneGeneration":7','"sceneGeneration":9').Replace('SceneGeneration = 7','SceneGeneration = 9')
    [IO.File]::WriteAllText($last,$gap)
    $null = Invoke-RecordedCheck $run 'Broken scene sequence' -Reject
    [IO.File]::WriteAllText($last,$clean.TrimEnd())
    $null = Invoke-RecordedCheck $run 'Incomplete event file' -Reject
    [IO.File]::WriteAllText($last,$clean)
    [IO.File]::WriteAllText($first,[IO.File]::ReadAllText($first).Replace('27110683','27110684'))
    $null = Invoke-RecordedCheck $run 'Steam 27110683' -Reject
    [IO.File]::WriteAllLines($first,[string[]]$rows[0..3])
    & "$PSScriptRoot/Test-CreatorFollow.ps1" -KitDirectory $KitDirectory -BepDirectory $BepDirectory `
        -ObserverPackage $ObserverPackage -CompanionProject $CompanionProject -TimingProject $timing `
        -Recording $log -OutputDirectory (Join-Path $root 'follow game')
    if (Test-Path -LiteralPath $env:RIZ_GAME) {throw 'Replay touched the game.'}
    "PASS Creator replay ($script:checked checks), SDK preview and be.789 with an SDK project, two rotated files"
} finally { $env:RIZ_GAME = $oldGame }
