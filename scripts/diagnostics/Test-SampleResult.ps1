#requires -Version 7.2
# Offline parser fixtures only. No game process or user files are required.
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
