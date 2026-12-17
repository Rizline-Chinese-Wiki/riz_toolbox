#requires -Version 7.2
# Offline parser fixtures only. No game process or user files are required.
param([string]$ReportPath=(Join-Path $PSScriptRoot '../Get-RizRunReport.ps1'))
$ErrorActionPreference='Stop'
$measure=Join-Path $PSScriptRoot 'Measure-SampleResult.ps1'
$run='a'*32
$chart='chart.sample.EZ'
$lines=@(
    "[Info] [sample.play-keys] Bound toggle to F6."
    "[Info] [sample.play-keys] Bound retry to F7."
    "[Info] [sample.live-info] Final score 4321, raw completion 0.56, run $run."
    "[Info] [sample.hook-monitor] GetJudge $($run): 6 before, 6 after, 6 paired. Last invocation 10."
    "[Info] [sample.judgement-analysis] Judgement analysis $($run): 5 associated returns, early 1, late 2, 4 timed, 0 uncalibrated. Absolute ms [0,30) / [30,60) / [60,90) / [90,+inf): 1 / 1 / 0 / 2"
    "[Info] Observed game event game.run.finished: RunFinished { RunId = $run, ChartId = $chart, Score = 4321, RawCompletion = 0.56, Perfect = 4, MaxPerfect = 2, Bad = 0, Miss = 1, Crashed = False, Skipped = False, SessionId = $('b'*32), Revision = 30, SceneGeneration = 8, AssociatedWithObservedStart = True, EndReason = Completed }"
)
$report=& $measure -Lines $lines -RunId $run -ChartId $chart
if (!$report.completed -or $report.score -ne 4321 -or $report.timed -ne 4 -or $report.paired -ne 6) {throw 'Missed the valid fixture.'}
$failed=$lines -creplace 'Crashed = False','Crashed = True' -creplace 'EndReason = Completed','EndReason = Failed'
if ((& $measure -Lines $failed -RunId $run -ChartId $chart).completed) { throw 'Classified a failure as a clear.' }
function Reject([string[]]$Rows) {
    try { $null=& $measure -Lines $Rows -RunId $run -ChartId $chart }
    catch { return }
    throw 'Accepted a contradictory result fixture.'
}
Reject ($lines+$lines[-1])
Reject ($lines -creplace 'Final score 4321','Final score 100')
Reject ($lines -creplace '6 after','7 after')
Reject ($lines -creplace '4 timed','3 timed')
Reject ($lines -creplace '0 uncalibrated','2 uncalibrated')
Reject ($lines -creplace "run $run","run $('c'*32)")
Reject ($lines -creplace 'Crashed = False','Crashed = True')
Reject ($lines -creplace 'AssociatedWithObservedStart = True','AssociatedWithObservedStart = False')
Reject ($lines -creplace 'F7','F5')
'11 offline sample-result cases passed.'

# The author-facing reader uses real log prefixes and requires both lifecycle
# boundaries. It must not borrow keys or results from a previous chart or game.
$file=[IO.Path]::GetTempFileName()
try {
    $stamp='2026-12-16T03:00:00.0000000+00:00'
    $session='b'*32
    $header="$stamp [Info] RizToolbox 0.4.0 starting; adapter profile steam-27110683; diagnostic session 20261216T030000000Z-$('c'*32)."
    $begin="$stamp [Info] Observed game event game.run.started: RunStarted { RunId = $run, ChartId = $chart, SessionId = $session, Revision = 15, SceneGeneration = 7 }"
    $end="$stamp [Info] Observed lifecycle RunEnded: session=$session; revision=30; sceneGeneration=8; phase=Finished; run=$run; evidence=fixture"
    $record=@($header,"$stamp $($lines[0])","$stamp $($lines[1])",$begin,"$stamp $($lines[4])",$end,
        "$stamp $($lines[2])","$stamp $($lines[3])","$stamp $($lines[5])")
    function Read-Report($InputRows,[hashtable]$Options=@{}) {
        Set-Content -LiteralPath $file -Value $InputRows -Encoding utf8
        & $ReportPath -LogPath $file @Options
    }
    function Deny-Report($InputRows,[string]$Expected,[hashtable]$Options=@{}) {
        try {$null=Read-Report $InputRows $Options}
        catch {
            if ($_.Exception.Message -notlike "*$Expected*") {throw}
            return
        }
        throw "Accepted invalid run report, expected $Expected."
    }
    $result=Read-Report ($record -creplace 'chart.sample.EZ','chart.sample.IN') @{RequireKeys=$true;RequireClear=$true;Json=$true} | ConvertFrom-Json
    if ($result.chartId -cne 'chart.sample.IN' -or $result.early -ne 1 -or $result.late -ne 2 -or
        $result.perfect -ne 4 -or !$result.completed -or !$result.playKeysBound -or ($result.absoluteMilliseconds -join ',') -cne '1,1,0,2') {throw 'Invalid report.'}
    $noKeys=@($record | Where-Object {$_ -notlike '*sample.play-keys*'})
    if ((Read-Report $noKeys).playKeysBound) {throw 'Invented key bindings.'}
    Deny-Report ($record+$noKeys) 'Missing binding' @{RequireKeys=$true}
    Deny-Report ($record+$header) 'No matching official'
    Deny-Report ($record+$begin) 'Duplicate start'
    Deny-Report ($record+$end) 'duplicate RunEnded'
    Deny-Report ($record -creplace 'steam-27110683','steam-other') 'session header'
    Deny-Report ($record -creplace 'revision=30;', 'revision=29;') 'identities disagree'
    Deny-Report ($record -creplace 'sceneGeneration=8;', 'sceneGeneration=7;') 'identities disagree'
    Deny-Report ($record -creplace "session=$session;", "session=$('d'*32);") 'duplicate RunEnded'
    Deny-Report ($record -creplace 'Crashed = False','Crashed = True' -creplace 'EndReason = Completed','EndReason = Failed') 'stock clear' @{RequireClear=$true}
    Deny-Report ($record -creplace '4 timed','0 timed' -creplace '1 / 1 / 0 / 2','0 / 0 / 0 / 0') 'stock clear' @{RequireClear=$true}
    $newer=$record+($begin.Replace($run,'e'*32))
    Deny-Report $newer 'duplicate RunEnded'
    if ((Read-Report $newer @{RunId=$run}).runId -cne $run) {throw 'Explicit run selection failed.'}
    'PASS independent kit run selection, key bindings, lifecycle identity, timing and clear requirements'
    $localRow="$stamp [Info] LocalResultDisplayed "+(@{
        localSessionId=$session;windowId='framework.local-result/local-result-1';RunGeneration=1
        Song=@{Namespace='sample.local-library';Id='tide-signal'};SongRevision=3;ChartId='easy'
        Score=0;RawCompletion=0;Perfect=0;MaxPerfect=0;Bad=0;Miss=1;Crashed=$false;Skipped=$false;endReason='Completed'
    }|ConvertTo-Json -Depth 3 -Compress)
    $retry=$localRow.Replace('local-result-1','local-result-2').Replace('"RunGeneration":1','"RunGeneration":2').Replace('"RawCompletion":0','"RawCompletion":0.75')
    $mixed=$record+@($localRow,$retry)
    $both=@(Read-Report $mixed @{Local=$true})
    if ($both.Count -ne 2 -or $both[0].Miss -ne 1 -or $both[1].Song.Id -cne 'tide-signal' -or
        $both[1].RunGeneration -ne 2 -or $both[1].RawCompletion -ne 0.75) {throw 'LOCAL retries were not preserved.'}
    $single=Read-Report ($mixed+@($header,$retry)) @{Local=$true;Json=$true}|ConvertFrom-Json -NoEnumerate
    if ($single -isnot [array] -or $single.Length -ne 1 -or $single[0].RunGeneration -ne 2 -or
        (Read-Report $mixed).runId -cne $run) {throw 'Official and LOCAL sessions were mixed.'}
    Deny-Report ($mixed+@($header,$localRow.Replace('[Info]','[Info] [sample.local-library]'))) 'No confirmed LOCAL' @{Local=$true}
    Deny-Report ($mixed+@($retry)) 'Duplicate LOCAL' @{Local=$true}
    Deny-Report @($header,$retry.Replace('local-result-2','local-result-3')) 'window identity' @{Local=$true}
    Deny-Report @($header,$localRow.Replace('tide-signal','../demo')) 'chart identity' @{Local=$true}
    Deny-Report @($header,$localRow.Replace('"Miss":1','"Miss":-1')) 'judgement count' @{Local=$true}
    Deny-Report @($header,$localRow.Replace('"Crashed":false','"Crashed":"false"')) 'result fields' @{Local=$true}
    Deny-Report $mixed 'only to official' @{Local=$true;RequireClear=$true}
    'PASS LOCAL window reports, retries, session separation, JSON and invalid records'
} finally {Remove-Item -LiteralPath $file -Force}
