#requires -Version 7.2
# Offline parser fixtures only. No game process or user files are required.
param([string]$ReportPath=(Join-Path $PSScriptRoot '../Get-RizRunReport.ps1'))
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$measure=Join-Path $PSScriptRoot 'Measure-SampleResult.ps1'
$run='a'*32
$chart='chart.sample.EZ'
$lines=@(
    "[Info] [sample.play-keys] Bound toggle to F6."
    "[Info] [sample.play-keys] Bound retry to F7."
    "[Info] [sample.live-info] Final score 4321, raw completion 0.56, run $run."
    "[Info] [sample.hook-monitor] GetJudge $($run): 6 before, 6 after, 6 paired. Last invocation 10."
    "[Info] [sample.judgement-analysis] Judgement analysis $($run): 5 associated returns, sampled early 1, late 2, 4 timed, 0 uncalibrated. Final Fast 3, Late 0. 1 non-timing, 0 invalid. Absolute ms [0,30) / [30,60) / [60,90) / [90,+inf): 1 / 1 / 0 / 2"
    "[Info] Observed game event game.run.finished: RunFinished { RunId = $run, ChartId = $chart, Score = 4321, RawCompletion = 0.56, Perfect = 4, MaxPerfect = 2, Bad = 0, Miss = 1, Crashed = False, Skipped = False, SessionId = $('b'*32), Revision = 30, SceneGeneration = 8, Timing = ResultTiming { Fast = 3, Late = 0 }, AssociatedWithObservedStart = True, EndReason = Completed }"
)
$report=& $measure -Lines $lines -RunId $run -ChartId $chart
if (!$report.completed -or $report.score -ne 4321 -or $report.timed -ne 4 -or $report.paired -ne 6 -or
    $report.associated -ne 5 -or $report.nonTiming -ne 1 -or $report.invalid -ne 0) {throw 'Missed the valid fixture.'}
$failed=$lines -creplace 'Crashed = False','Crashed = True' -creplace 'EndReason = Completed','EndReason = Failed'
if ((& $measure -Lines $failed -RunId $run -ChartId $chart).completed) { throw 'Classified a failure as a clear.' }
$lateFinal=$lines -creplace 'Final Fast 3, Late 0','Final Fast/Late unavailable'
$late=& $measure -Lines $lateFinal -RunId $run -ChartId $chart
if ($late.finalFast -ne 3 -or $late.finalLate -ne 0) {throw 'Lost the later stock result.'}
$noFinal=$lateFinal -creplace 'ResultTiming \{ Fast = 3, Late = 0 \}','' -creplace 'early 1, late 2','early 0, late 0'
$sampled=& $measure -Lines $noFinal -RunId $run -ChartId $chart
if ($null -ne $sampled.finalFast -or $null -ne $sampled.finalLate -or $sampled.sampledEarly -ne 0 -or
    $sampled.sampledLate -ne 0) {throw 'Substituted sampled counters for missing final counts.'}
$noTime=$lines -creplace 'early 1, late 2','early/late unavailable' -creplace '4 timed, 0 uncalibrated','0 timed, 2 uncalibrated' -creplace
    '1 non-timing, 0 invalid','2 non-timing, 1 invalid' -creplace 'Absolute ms .*','Absolute ms unavailable.'
function Reject([string[]]$Rows,[string]$Expected='') {
    try { $null=& $measure -Lines $Rows -RunId $run -ChartId $chart }
    catch {
        if ($_.Exception.Message -notlike "*$Expected*") {throw}
        return
    }
    throw 'Accepted a contradictory result fixture.'
}
Reject ($lines+$lines[-1])
Reject ($lines -creplace "ChartId = $chart,", 'ChartId = ,') 'observed start'
Reject ($lines -creplace 'Final score 4321','Final score 100')
Reject ($lines -creplace '6 after','7 after')
Reject ($lines -creplace '4 timed','3 timed')
Reject ($lines -creplace '0 uncalibrated','2 uncalibrated')
Reject ($lines -creplace '1 non-timing','0 non-timing') 'contradictory judgement counts'
Reject ($lines -creplace '0 invalid','1 invalid') 'contradictory judgement counts'
Reject ($lines -creplace 'Final Fast 3','Final Fast 4') 'Final Fast/Late'
Reject ($lines -creplace 'ResultTiming \{ Fast = 3, Late = 0 \}','') 'Final Fast/Late'
Reject ($lines -creplace 'Final Fast 3, Late 0','Final Fast 3') 'Malformed judgement'
Reject ($lines -creplace 'early 1, late 2','early 1, late -2') 'Malformed judgement'
Reject ($lines -creplace '0 invalid\. ','') 'Malformed judgement'
Reject ($lines -creplace '1 / 1 / 0 / 2','1 / 1 / 0') 'Malformed judgement'
Reject ($lines -creplace '1 / 1 / 0 / 2','0 / 0 / 0 / 0') 'bins do not sum'
Reject ($lines -creplace 'Absolute ms .*','Absolute ms unavailable.') 'distribution contradicts'
Reject ($noTime -creplace 'Absolute ms unavailable\.','Absolute ms [0,30) / [30,60) / [60,90) / [90,+inf): 0 / 0 / 0 / 0') 'distribution contradicts'
Reject ($lines+($lines[4] -creplace 'Absolute ms .*','')) 'Expected one judgement report'
Reject ($lines -creplace '0\.56','1E9999') 'raw completion'
Reject ($lines -creplace "run $run","run $('c'*32)")
Reject ($lines -creplace 'Crashed = False','Crashed = True')
Reject ($lines -creplace 'AssociatedWithObservedStart = True','AssociatedWithObservedStart = False')
Reject ($lines -creplace 'F7','F5')
'PASS sample-result timing evidence, stock and sampled counters, hook pairs and malformed reports'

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
    if ($result.chartId -cne 'chart.sample.IN' -or $result.sampledEarly -ne 1 -or $result.sampledLate -ne 2 -or
        $result.finalFast -ne 3 -or $result.finalLate -ne 0 -or
        $result.perfect -ne 4 -or !$result.completed -or !$result.playKeysBound -or ($result.absoluteMilliseconds -join ',') -cne '1,1,0,2') {throw 'Invalid report.'}
    if ($result.chartIdSource -cne 'Both') {throw 'Lost matching chart metadata.'}
    $missingEnd=$record.Clone()
    $missingEnd[-1]=$missingEnd[-1].Replace($chart,'')
    $missingStart=$record.Clone()
    $missingStart[3]=$begin.Replace($chart,'')
    $fromStart=Read-Report $missingEnd
    $fromEnd=Read-Report $missingStart
    if ($fromStart.chartId -cne $chart -or $fromEnd.chartId -cne $chart -or
        $fromStart.chartIdSource -cne 'RunStarted' -or $fromEnd.chartIdSource -cne 'RunFinished') {
        throw 'Lost the only observed chart ID.'
    }
    $noId=$record -creplace [regex]::Escape($chart),''
    Deny-Report $noId 'Missing chart ID'
    $otherId=$record.Clone()
    $otherId[-1]=$otherId[-1].Replace($chart,'chart.other.IN')
    Deny-Report $otherId 'chart IDs disagree'
    Deny-Report ($record+@($otherId[-1])) 'Expected one result'
    Deny-Report ($missingEnd -creplace 'Revision = 15','Revision = 31') 'identities disagree'
    Deny-Report ($missingStart -creplace 'SceneGeneration = 7','SceneGeneration = 9') 'identities disagree'
    Deny-Report ($missingEnd -creplace 'AssociatedWithObservedStart = True','AssociatedWithObservedStart = False') 'associated stock result'
    $newUnknown=$record+@($begin.Replace($chart,'').Replace($run,'d'*32))
    Deny-Report $newUnknown 'duplicate RunEnded'
    if ((Read-Report $newUnknown @{RunId=$run}).runId -cne $run) {throw 'Lost explicit run selection.'}
    Deny-Report ($record+@($begin.Replace($chart,'local.test').Replace($run,'d'*32))) 'Unrecognized chart ID'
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
    $timedFailure=$record -creplace 'Crashed = False','Crashed = True' -creplace 'EndReason = Completed','EndReason = Failed'
    $withSamples=Read-Report $timedFailure @{}
    if ($withSamples.completed -or $withSamples.timed -ne 4 -or $withSamples.absoluteMilliseconds.Count -ne 4) {
        throw 'A failed run lost its measured samples.'
    }
    Deny-Report $timedFailure 'stock clear' @{RequireClear=$true}
    $withoutMs=$record.Clone()
    $withoutMs[4]="$stamp $($noTime[4])"
    $missing=Read-Report $withoutMs @{Json=$true} | ConvertFrom-Json
    if (!$missing.completed -or $missing.timed -ne 0 -or $missing.uncalibrated -ne 2 -or $missing.nonTiming -ne 2 -or
        $missing.invalid -ne 1 -or $null -ne $missing.absoluteMilliseconds -or $null -ne $missing.sampledEarly -or
        $null -ne $missing.sampledLate -or $missing.finalFast -ne 3 -or $missing.finalLate -ne 0) {throw 'Invalid unmeasured report.'}
    Deny-Report $withoutMs 'stock clear' @{RequireClear=$true}
    $failedWithoutMs=$timedFailure.Clone()
    $failedWithoutMs[4]=$withoutMs[4]
    $neither=Read-Report $failedWithoutMs @{Json=$true} | ConvertFrom-Json
    if ($neither.completed -or $neither.timed -ne 0 -or $null -ne $neither.absoluteMilliseconds -or $neither.finalLate -ne 0) {
        throw 'Missing measurement and a recorded zero must remain distinct after a failed run.'
    }
    Deny-Report $failedWithoutMs 'stock clear' @{RequireClear=$true}
    $newer=$record+($begin.Replace($run,'e'*32))
    Deny-Report $newer 'duplicate RunEnded'
    if ((Read-Report $newer @{RunId=$run}).runId -cne $run) {throw 'Explicit run selection failed.'}
    'PASS independent kit run selection, key bindings, lifecycle identity, timing and clear requirements'

    # PlayKeys can be queried mid-song, with neither a start nor a final result.
    $keys=@{PlayKeys=$true}
    $starting="$stamp [Info] Runtime mode Standard; full tick audit=False; proof plugins=False; optional writes=True; fixed at startup. Full installation validation at startup. "
    $prefix="$stamp [Info] [sample.play-keys] PlayKeys"
    $request='1'*32
    $pause="$prefix key=F6 action=Pause run=$run request=$request stage=accepted"
    $done=$pause.Replace('accepted','completed state=Succeeded dispatched=True immediate=False error=-')
    $retryId='2'*32
    $retryKey="$prefix key=F7 action=Retry run=$run request=$retryId stage=accepted"
    $retryDone=$retryKey.Replace('accepted','completed state=Succeeded dispatched=True immediate=- error=-')
    $refused="$prefix key=F6 action=Resume run=$run request=- stage=rejected error=Conflict"
    $pending="$prefix key=F7 action=Retry run=- request=- stage=ignored reason=Pending error=-"
    $focus="$prefix key=F6 action=Toggle run=- request=- stage=ignored reason=Focus error=-"
    $noRun=$focus.Replace('Focus','NoRun')
    $unavailable=$focus.Replace('Focus error=-','StateUnavailable error=NotReady')
    $presses=@(Read-Report @("$header ",$pause,$pending,"$done ",$focus,$noRun,$unavailable,$refused,$retryKey) $keys)
    if ($presses.Count -ne 7 -or $presses[0].stage -cne 'completed' -or $presses[0].action -cne 'Pause' -or
        $presses[0].state -cne 'Succeeded' -or !$presses[0].dispatched -or $presses[0].immediate -ne $false -or
        $presses[0].requestId -cne $request -or $presses[0].runId -cne $run -or
        ($presses[1..4].reason -join ',') -cne 'Pending,Focus,NoRun,StateUnavailable' -or
        $presses[1].stage -cne 'ignored' -or $null -ne $presses[1].requestId -or $null -ne $presses[2].runId -or
        $presses[4].error -cne 'NotReady' -or $presses[5].stage -cne 'rejected' -or $presses[5].error -cne 'Conflict' -or
        $presses[6].stage -cne 'accepted' -or $null -ne $presses[6].state -or $null -ne $presses[6].dispatched) {
        throw 'PlayKeys confused ignored, rejected, pending and completed commands.'
    }
    $singleKey=Read-Report @($header,$pause,$starting,$header,$retryKey,$retryDone) @{PlayKeys=$true;Json=$true} | ConvertFrom-Json -NoEnumerate
    if ($singleKey -isnot [array] -or $singleKey.Count -ne 1 -or $singleKey[0].key -cne 'F7' -or
        $singleKey[0].action -cne 'Retry' -or $singleKey[0].dispatched -ne $true -or $null -ne $singleKey[0].immediate) {
        throw 'Invalid PlayKeys JSON or mixed sessions.'
    }
    foreach ($terminal in 'Cancelled','Rejected','Unknown') {
        $outcome=$pause.Replace('accepted',"completed state=$terminal dispatched=- immediate=- error=TargetExpired")
        $attempt=Read-Report @($header,$pause,$outcome) $keys
        if ($attempt.state -cne $terminal -or $attempt.error -cne 'TargetExpired' -or
            $null -ne $attempt.dispatched -or $null -ne $attempt.immediate) {throw 'Invented a PlayKeys dispatch.'}
    }
    Deny-Report $record 'No PlayKeys' $keys
    Deny-Report @($header,$pause,$done,$starting) 'session header' $keys
    Deny-Report @($header,$pause,$starting.Replace('Standard','Developer'),$done) 'session header' $keys
    Deny-Report @($header,$pause,$starting,$header.Replace('0.4.0','0.3.9'),$retryKey) 'session header' $keys
    Deny-Report ($record+@($starting)) 'session header'
    $pluginLine=$starting.Replace('[Info]','[Info] [other]')
    if ((Read-Report @($header,$pause,$pluginLine,$done) $keys).state -cne 'Succeeded') {
        throw 'A plugin message incorrectly invalidated the session.'
    }
    Deny-Report @($header,$pause.Replace('[Info]','[Info] [other]'),$pause.Replace('[Info]','[Warning]'),
        $done.Replace($stamp,'fake')) 'No PlayKeys' $keys
    Deny-Report @($header,$pause,$header,$done) 'Unmatched' $keys
    Deny-Report @($header,$pause,$header.Replace('27110683','other'),$done) 'session header' $keys
    Deny-Report @($header,$pause,$pause) 'duplicate PlayKeys acceptance' $keys
    Deny-Report @($header,$pause,$done,$done) 'duplicate PlayKeys completion' $keys
    foreach ($wrong in $done.Replace($run,'e'*32),$done.Replace($request,'3'*32),$done.Replace('Pause','Resume')) {
        Deny-Report @($header,$pause,$wrong) 'Unmatched' $keys
    }
    Deny-Report @($header,$retryKey.Replace('F7','F6')) 'action or identity' $keys
    Deny-Report @($header,$focus.Replace('Toggle','Pause')) 'action or identity' $keys
    Deny-Report @($header,$refused.Replace('request=-',"request=$request")) 'action or identity' $keys
    Deny-Report @($header,$focus.Replace('Focus','StateUnavailable')) 'ignore reason' $keys
    Deny-Report @($header,$pause,$done.Replace('dispatched=True','dispatched=-')) 'Invalid PlayKeys receipt' $keys
    Deny-Report @($header,$pause,$done.Replace('error=-','error=Conflict')) 'Invalid PlayKeys receipt' $keys
    Deny-Report @($header,$pause) 'cannot be combined' @{PlayKeys=$true;Local=$true}
    Deny-Report @($header,$pause) 'cannot be combined' @{PlayKeys=$true;RequireKeys=$true}
    Deny-Report ($noKeys+@($pause,$done)) 'Missing binding' @{RequireKeys=$true}
    'PASS PlayKeys requests, ignored keys, completion evidence, identity and session boundaries'

    # A dispatch alone says nothing about the next run. Retry observations
    # enrich one key press, even if the new run appears before the receipt.
    foreach ($field in 'paused','levelOver','nextRunId','nextRunMs','sameChart') {
        if ($null -ne $singleKey[0].$field) {throw "Invented $field for a legacy F7 receipt."}
    }
    $nextRun='d'*32
    $retryPrefix="${prefix}Retry request=$retryId run=$run"
    $bound="$retryPrefix stage=bound paused=True levelOver=False session=$session revision=15 chart=$chart"
    $observed="$retryPrefix stage=observed session=$session revision=20 nextRun=$nextRun nextRunMs=9299 chart=$chart"
    $boundRows=@($header,$retryKey,$bound)
    foreach ($early in $true,$false) {
        $tail=if ($early) {@("$observed ",$retryDone)} else {@($retryDone,$observed)}
        $events=Read-Report ($boundRows+$tail) @{PlayKeys=$true;Json=$true} | ConvertFrom-Json -NoEnumerate
        if ($events -isnot [array] -or $events.Count -ne 1 -or $events[0].requestId -cne $retryId -or
            $events[0].runId -cne $run -or $events[0].stage -cne 'completed' -or $events[0].state -cne 'Succeeded' -or
            $events[0].paused -isnot [bool] -or !$events[0].paused -or $events[0].levelOver -isnot [bool] -or $events[0].levelOver -or
            $events[0].nextRunMs -isnot [long] -or $events[0].nextRunMs -ne 9299 -or
            $events[0].nextRunId -cne $nextRun -or $events[0].sameChart -isnot [bool] -or !$events[0].sameChart) {
            throw 'Lost F7 evidence or emitted extra key presses.'
        }
    }
    $different=@(Read-Report ($boundRows+@($retryDone,$observed.Replace($chart,'chart.sample.ez'),$pause,$done)) $keys)
    if ($different.Count -ne 2 -or $different[0].nextRunId -cne $nextRun -or $different[0].sameChart -isnot [bool] -or $different[0].sameChart -or
        $different[1].key -cne 'F6' -or $null -ne $different[1].nextRunId) {throw 'Confused F6 with F7 or folded chart identity.'}
    foreach ($index in 2,4) {
        $rows=@($header,$retryKey,$bound,$retryDone,$observed)
        $rows[$index]=$rows[$index].Replace($chart,'-')
        $unknown=Read-Report $rows $keys
        if ($unknown.nextRunId -cne $nextRun -or $null -ne $unknown.sameChart) {throw 'Guessed a chart or lost a new run.'}
    }
    $unbound="$retryPrefix stage=bound paused=False levelOver=True session=- revision=- chart=-"
    $partial=Read-Report @($header,$retryKey,$unbound,$retryDone) $keys
    if ($partial.paused -ne $false -or $partial.levelOver -ne $true -or $null -ne $partial.nextRunId -or
        $null -ne $partial.sameChart) {throw 'Confused a result-page F7 with an observed new run.'}
    $spoofed=Read-Report ($boundRows+@($retryDone,$observed.Replace('[Info]','[Info] [other]'),
        $observed.Replace('[Info]','[Warning]'),$observed.Replace($stamp,'fake'),$observed.Replace('play-keys','Play-Keys'))) $keys
    if ($null -ne $spoofed.nextRunId -or $null -ne $spoofed.sameChart) {throw 'Accepted forged F7 observation prefix.'}

    foreach ($wrong in $observed.Replace($session,'e'*32),$observed.Replace($run,'f'*32),$observed.Replace($nextRun,$run),
        $observed.Replace('revision=20','revision=15'),$observed.Replace('revision=20','revision=14'),$observed.Replace($retryId,'3'*32)) {
        Deny-Report ($boundRows+@($retryDone,$wrong)) 'PlayKeys' $keys
    }
    Deny-Report @($header,$retryKey,$observed) 'PlayKeys' $keys
    Deny-Report @($header,$retryKey,$unbound,$observed) 'PlayKeys' $keys
    Deny-Report @($header,$retryKey,$bound.Replace($run,'e'*32)) 'PlayKeys' $keys
    Deny-Report @($header,$retryKey,$bound.Replace('revision=15','revision=0')) 'PlayKeys' $keys
    Deny-Report @($header,$retryKey,$retryDone,$bound) 'PlayKeys' $keys
    Deny-Report ($boundRows+@($bound)) 'PlayKeys' $keys
    Deny-Report ($boundRows+@($observed,$retryDone,$observed)) 'PlayKeys' $keys
    Deny-Report ($boundRows+@($retryDone,$retryKey.Replace($retryId,'3'*32),$observed)) 'PlayKeys' $keys
    Deny-Report ($boundRows+@($retryDone,$pause,$done,$observed)) 'PlayKeys' $keys
    foreach ($state in 'Rejected','Cancelled','Unknown') {
        $failed=$retryKey.Replace('accepted',"completed state=$state dispatched=- immediate=- error=Conflict")
        Deny-Report ($boundRows+@($failed,$observed)) 'PlayKeys' $keys
        $beforeFailure=Read-Report ($boundRows+@($observed,$failed)) $keys
        if ($beforeFailure.nextRunId -cne $nextRun -or $beforeFailure.state -cne $state -or
            $null -ne $beforeFailure.dispatched) {throw 'Lost the order or result of the original request.'}
    }
    $retained=@(Read-Report ($boundRows+@($pending,$retryDone,$refused,$observed)) $keys)
    if ($retained.Count -ne 3 -or $retained[0].nextRunId -cne $nextRun -or !$retained[0].sameChart) {
        throw 'A pending or rejected command cancelled the retry observation.'
    }
    foreach ($ms in '0','60000') {
        $edge=Read-Report ($boundRows+@($observed.Replace('nextRunMs=9299',"nextRunMs=$ms"))) $keys
        if ($edge.nextRunMs -isnot [int] -or $edge.nextRunMs -ne [int]$ms) {throw 'Lost a valid F7 duration.'}
    }
    foreach ($ms in '60001','01','-1','0.1','') {
        Deny-Report ($boundRows+@($observed.Replace('nextRunMs=9299',"nextRunMs=$ms"))) 'PlayKeys' $keys
    }
    $tide='riztoolbox.local/sample.local-library/tide-signal/chart/easy'
    $localBind=$bound.Replace($chart,$tide)
    foreach ($target in $tide,$tide.Replace('easy','hard'),$tide.Replace('sample.local-library','other.provider'),
            $tide.Replace('tide-signal','another-song'),$chart) {
        $found=Read-Report @($header,$retryKey,$localBind,$retryDone,$observed.Replace($chart,$target)) $keys
        if ($found.nextRunId -cne $nextRun -or $found.sameChart -isnot [bool] -or
            $found.sameChart -ne ($target -ceq $tide)) {throw 'F7 did not compare the complete LOCAL chart identity.'}
    }
    foreach ($bad in $tide.Replace('chart/',''),$tide.Replace('tide-signal','..'),$tide.Replace('/easy','/'),
            $tide.Replace('easy','.'),$tide.Replace('easy',('x'*129)),"$tide/file.json",'C:\songs\custom.chart') {
        Deny-Report @($header,$retryKey,$localBind,$observed.Replace($chart,$bad)) 'PlayKeys' $keys
    }
    $longChart='chart.'+('x'*122)
    $limit=Read-Report @($header,$retryKey,$bound.Replace($chart,$longChart),$observed.Replace($chart,$longChart)) $keys
    if (!$limit.sameChart -or $limit.stage -cne 'accepted') {throw 'Valid chart at the length limit was lost.'}
    Deny-Report ($boundRows+@($observed.Replace($chart,($longChart+'x')))) 'PlayKeys' $keys
    Deny-Report @($header,$pause,$bound.Replace($retryId,$request)) 'PlayKeys' $keys
    'PASS F7 receipt ordering, lifecycle identity, unknown charts and stale or forged observations'

    $summaryOptions=@{RetrySummary=$true;Json=$true}
    $binding="$stamp [Info] [sample.play-keys] Bound retry to F7. "
    $warning="$stamp [Warning] [sample.play-keys] F7 unavailable: C:\private\secret.txt "
    # Player-facing hints are not receipts or lifecycle events.
    $hint="$stamp [Info] [sample.play-keys] F7 诊断 #2 请求后 9299 毫秒观察到新局（同谱）。画面和声音需另行确认。"
    $only=Read-Report @($header,$binding,$hint) $summaryOptions | ConvertFrom-Json
    if ($only.registration -cne 'Bound' -or $only.pressRecords -ne 0 -or $null -ne $only.last) {
        throw 'F7 registration was counted as a key press.'
    }
    $hidden=Read-Report @($header,$binding,$warning) $summaryOptions
    if (($hidden | ConvertFrom-Json).registration -cne 'Unavailable' -or $hidden -match 'private|secret' -or
        ((Read-Report @($header,$warning) @{RetrySummary=$true}) -join ' ') -match 'private|secret') {
        throw 'F7 registration failure was lost or exposed private text.'
    }
    $noEvidence=Read-Report @($header,$binding.Replace('[Info]','[Info] [other]'),$warning.Replace($stamp,'fake'),
        $binding.Replace('F7','F6'),$pause,$done) $summaryOptions | ConvertFrom-Json
    if ($noEvidence.registration -cne 'NotObserved' -or $noEvidence.pressRecords -ne 0) {throw 'Invented F7 evidence.'}
    $rejected="$prefix key=F7 action=Retry run=$run request=- stage=rejected error=Conflict"
    $denied=Read-Report @($header,$rejected) $summaryOptions | ConvertFrom-Json
    if ($denied.acceptedRequests -or $denied.last.error -cne 'Conflict' -or
        (Read-Report @($header,$rejected.Replace('Conflict','ConfidentialName')) $summaryOptions) -match 'ConfidentialName') {
        throw 'Lost a known rejection or exposed an arbitrary log token.'
    }
    $dispatch=Read-Report ($boundRows+@($retryDone,$hint)) $summaryOptions | ConvertFrom-Json
    if ($dispatch.dispatchedRequests -ne 1 -or $dispatch.observedRuns -or $null -ne $dispatch.lastObservedMs) {
        throw 'An F7 receipt was counted as a new run.'
    }
    $failed=Read-Report ($boundRows+@($observed,$retryKey.Replace('accepted','completed state=Rejected dispatched=- immediate=- error=Conflict'))) $summaryOptions | ConvertFrom-Json
    if ($failed.dispatchedRequests -or $failed.observedRuns -ne 1 -or $failed.last.state -cne 'Rejected') {
        throw 'A new run was counted as a dispatched F7 command.'
    }
    Deny-Report @($header,$binding,$done) 'Unmatched' $summaryOptions
    Deny-Report ($boundRows+@($retryDone,$pause,$done,$observed)) 'PlayKeys' $summaryOptions
    Deny-Report @($header,$binding,$starting) 'session header' $summaryOptions
    Deny-Report @($header,$binding) 'cannot be combined' @{RetrySummary=$true;PlayKeys=$true}

    $folder=Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
    $log=Join-Path $folder 'toolbox.log'
    $null=New-Item -ItemType Directory -Path $folder
    try {
        Set-Content -LiteralPath "$log.3" -Value @($header,$warning,$retryKey,$retryDone)
        Set-Content -LiteralPath "$log.2" -Value @($starting,$header,$binding,$retryKey,$localBind)
        Set-Content -LiteralPath $log -Value @($observed.Replace($chart,$tide),$pause,$done)
        try { $null=& $ReportPath -LogDirectory $folder -RetrySummary; throw 'Bridged a missing rotation.' }
        catch { if ($_.Exception.Message -notlike '*session header*') { throw } }
        Set-Content -LiteralPath "$log.1" -Value @($pending,$retryDone)
        $summary=& $ReportPath -LogDirectory $folder -RetrySummary -Json | ConvertFrom-Json
        if ($summary.registration -cne 'Bound' -or $summary.pressRecords -ne 2 -or $summary.acceptedRequests -ne 1 -or
            $summary.dispatchedRequests -ne 1 -or $summary.observedRuns -ne 1 -or $summary.lastObservedMs -ne 9299 -or
            !$summary.lastObservedSameChart -or $summary.last.reason -cne 'Pending') {throw 'Lost F7 evidence across rotation.'}
        if (((& $ReportPath -LogPath $folder -RetrySummary) -join ' ') -notmatch '9299' -or
            @(& $ReportPath -LogDirectory $folder -PlayKeys).Count -ne 3) {throw 'Invalid offline text or PlayKeys report.'}
        Set-Content -LiteralPath $log -Value @($starting,$header,$pause,$done)
        $fresh=& $ReportPath -LogDirectory $folder -RetrySummary -Json | ConvertFrom-Json
        if ($fresh.registration -cne 'NotObserved' -or $fresh.pressRecords) {throw 'Reused an older F7 session.'}
    } finally {
        foreach ($part in $log,"$log.1","$log.2","$log.3") { [IO.File]::Delete($part) }
        [IO.Directory]::Delete($folder)
    }
    'PASS offline F7 summary, redaction, registration, dispatch, new runs and contiguous rotation'

    # NativeLocalRunResultSink reports a verified stock page. A pause retry can
    # skip generation 2 because no result page was displayed for that attempt.
    $localPrefix="$stamp [Info] LocalResultDisplayed "
    $body=@{
        windowId='LevelOver/1/-14320';surface='LevelOverControl.SetDetails';localSessionId=$session
        Song=@{Namespace='sample.local-library';Id='tide-signal'};SongRevision=3;ChartId='easy';RunGeneration=1
        Score=0;RawCompletion=0;Perfect=0;MaxPerfect=0;Bad=0;Miss=1;Crashed=$false;Skipped=$false;endReason='Completed'
    }
    $localRow=$localPrefix+($body|ConvertTo-Json -Depth 3 -Compress)+' '
    $retry=$localRow.Replace($body.windowId,'LevelOver/3/42186').Replace('"RunGeneration":1','"RunGeneration":3').Replace('"RawCompletion":0','"RawCompletion":0.75')
    $mixed=$record+@($localRow,$retry)
    Deny-Report ($mixed+@($starting)) 'session header' @{Local=$true}
    $both=@(Read-Report $mixed @{Local=$true})
    if ($both.Count -ne 2 -or $both[0].Miss -ne 1 -or $both[1].Song.Id -cne 'tide-signal' -or
        $both[0].windowId -cne $body.windowId -or $both[0].surface -cne $body.surface -or
        $both[1].RunGeneration -ne 3 -or $both[1].RawCompletion -ne 0.75) {throw 'LOCAL retries were not preserved.'}
    $single=Read-Report ($mixed+@($header,$retry)) @{Local=$true;Json=$true}|ConvertFrom-Json -NoEnumerate
    if ($single -isnot [array] -or $single.Length -ne 1 -or $single[0].RunGeneration -ne 3 -or
        $single[0].windowId -cne 'LevelOver/3/42186' -or $single[0].surface -cne $body.surface -or
        (Read-Report $mixed).runId -cne $run) {throw 'Official and LOCAL sessions were mixed.'}
    Deny-Report ($mixed+@($header,$localRow.Replace('[Info]','[Info] [sample.local-library]'))) 'No confirmed LOCAL' @{Local=$true}
    Deny-Report ($mixed+@($retry)) 'Duplicate LOCAL' @{Local=$true}
    Deny-Report ($mixed+@($retry.Replace('42186','2020'))) 'Duplicate LOCAL' @{Local=$true}
    if (@(Read-Report @($header,$localRow,$retry.Replace('42186','-14320')) @{Local=$true}).Count -ne 2) {
        throw 'Different generations in one scene were merged.'
    }
    foreach ($scene in '-2147483648','2147483647') {
        $edge=Read-Report @($header,$localRow.Replace('-14320',$scene)) @{Local=$true}
        if ($edge.windowId -cne "LevelOver/1/$scene") {throw 'Lost a signed scene ID.'}
    }
    foreach ($scene in '0','-0','+42','042','-042','2147483648','-2147483649','1/2','1\n','') {
        Deny-Report @($header,$localRow.Replace('-14320',$scene)) 'window identity' @{Local=$true}
    }
    foreach ($window in 'LevelOver/2/-14320','LevelOver/01/-14320','framework.local-result/local-result-1') {
        Deny-Report @($header,$localRow.Replace($body.windowId,$window)) 'window identity' @{Local=$true}
    }
    Deny-Report @($header,$localRow.Replace('LevelOver/1/','LevelOver/0/').Replace('"RunGeneration":1','"RunGeneration":0')) 'window identity' @{Local=$true}
    foreach ($surface in 'WindowCanvasControl.PopupWindow','LevelOverControl.setDetails') {
        Deny-Report @($header,$localRow.Replace($body.surface,$surface)) 'window identity' @{Local=$true}
    }
    foreach ($field in 'windowId','surface','RunGeneration','localSessionId','SongRevision') {
        $incomplete=$body.Clone()
        $incomplete.Remove($field)
        Deny-Report @($header,($localPrefix+($incomplete|ConvertTo-Json -Depth 3 -Compress))) 'window identity' @{Local=$true}
    }
    Deny-Report @($header,$localRow.Replace('tide-signal','../demo')) 'chart identity' @{Local=$true}
    Deny-Report @($header,$localRow.Replace('"Miss":1','"Miss":-1')) 'judgement count' @{Local=$true}
    Deny-Report @($header,$localRow.Replace('"Crashed":false','"Crashed":"false"')) 'result fields' @{Local=$true}
    Deny-Report $mixed 'only to official' @{Local=$true;RequireClear=$true}
    'PASS LOCAL stock result pages, signed scene IDs, pause retries, session separation, JSON and invalid records'
} finally {Remove-Item -LiteralPath $file -Force}
