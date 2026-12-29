#requires -Version 7.2
# Match one official result. Raw hit counts and elapsed-time
# measurements are separate. In particular, misses never imply a zero delta.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][AllowEmptyString()][string[]]$Lines,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$RunId,
    [Parameter(Mandatory)][AllowEmptyString()][ValidatePattern('\A(?:chart\.[A-Za-z0-9_.-]+)?\z')][string]$ChartId,
    [switch]$WithoutKeys
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
function Match-One([string]$Pattern,[string]$Name) {
    $matching=@($Lines -cmatch $Pattern)
    if ($matching.Count -ne 1) { throw "Expected one $Name for $RunId, observed $($matching.Count)." }
    return ,([regex]::Match($matching[0],$Pattern).Groups)
}
$finishPrefix="Observed game event game\.run\.finished: RunFinished \{ RunId = $RunId, "
if (@($Lines -cmatch $finishPrefix).Count -ne 1) {throw "Expected one result for $RunId."}
$finish=Match-One ($finishPrefix+'ChartId = (?<chart>chart\.[A-Za-z0-9_.-]+)?, ' +
    'Score = (?<score>-?\d+), RawCompletion = (?<raw>[-+0-9.Ee,]+), Perfect = (?<perfect>\d+), MaxPerfect = (?<maxPerfect>\d+), Bad = (?<bad>\d+), Miss = (?<miss>\d+), ' +
    'Crashed = (?<crash>True|False), Skipped = False, SessionId = (?<session>[a-f0-9]{32}), Revision = (?<revision>\d+), SceneGeneration = (?<scene>\d+), ' +
    'Timing = (?:ResultTiming \{ Fast = (?<fast>\d+), Late = (?<late>\d+) \})?, ' +
    'AssociatedWithObservedStart = True, EndReason = (?<reason>Completed|Failed) \}\s*$') 'associated stock result'

# Metadata can disappear at either boundary. Use the other chart ID only
# when the start and the associated result belong to this same run.
$endChart=$finish['chart'].Value
if (!$ChartId -and !$endChart) {throw 'Missing chart ID at both ends of the selected run.'}
if ($ChartId -and $endChart -and $ChartId -cne $endChart) {throw 'Start and result chart IDs disagree.'}
if (!$ChartId -or !$endChart) {
    $begin=Match-One ("Observed game event game\.run\.started: RunStarted \{ RunId = $RunId, " +
        'ChartId = (?<chart>chart\.[A-Za-z0-9_.-]+)?, SessionId = (?<session>[a-f0-9]{32}), ' +
        'Revision = (?<revision>\d+), SceneGeneration = (?<scene>\d+) \}\s*$') 'observed start'
    if ($begin['chart'].Value -cne $ChartId -or $begin['session'].Value -cne $finish['session'].Value -or
        [long]$begin['revision'].Value -ge [long]$finish['revision'].Value -or
        [long]$begin['scene'].Value -gt [long]$finish['scene'].Value) {
        throw 'Start and result identities disagree.'
    }
}
$live=Match-One ("\[sample\.live-info\] Final score (?<score>-?\d+), raw completion (?<raw>.+?), run $RunId\.\s*$") 'live display report'
$hooks=Match-One ("\[sample\.hook-monitor\] GetJudge "+$RunId+
    ': (?<before>\d+) before, (?<after>\d+) after, (?<pairs>\d+) paired\. Last invocation \d+\.\s*$') 'hook report'
$summary=Match-One "\[sample\.judgement-analysis\] Judgement analysis $($RunId): (?<text>.*)$" 'judgement report'
$timing=& "$PSScriptRoot/Measure-Judgement.ps1" -Summary $summary['text'].Value
$raw=[double]::Parse($finish['raw'].Value.Replace(',','.'),[Globalization.NumberStyles]::Float,[cultureinfo]::InvariantCulture)
if (![double]::IsFinite($raw) -or $finish['score'].Value -cne $live['score'].Value -or $finish['raw'].Value -cne $live['raw'].Value) {
    throw 'Sample score or raw completion differs from the observed stock result.'
}
# The sample may close on a scene change before RunFinished arrives.
if ($null -ne $timing.finalFast -and ([string]$timing.finalFast -cne $finish['fast'].Value -or
    [string]$timing.finalLate -cne $finish['late'].Value)) {
    throw 'Final Fast/Late differs from the observed stock result.'
}
$pairs=[long]$hooks['pairs'].Value
if (!$pairs -or $pairs -ne [long]$hooks['before'].Value -or $pairs -ne [long]$hooks['after'].Value -or
    $timing.associated -gt $pairs) {
    throw 'Unpaired hooks or contradictory judgement counts.'
}
$completed=($finish['reason'].Value -ceq 'Completed')
if ($completed -eq ($finish['crash'].Value -ceq 'True')) {throw 'Stock crash flag contradicts the end reason.'}
$keysBound=$true
foreach ($binding in 'toggle to F6','retry to F7') {
    if (!($Lines -cmatch ("\[sample\.play-keys\] Bound "+$binding+'\.\s*$'))) {
        $keysBound=$false
        if (!$WithoutKeys) {throw "Missing binding $binding."}
    }
}
[pscustomobject][ordered]@{
    runId=$RunId
    chartId=if ($ChartId) {$ChartId} else {$endChart}
    chartIdSource=if (!$ChartId) {'RunFinished'} elseif (!$endChart) {'RunStarted'} else {'Both'}
    endReason=$finish['reason'].Value;completed=$completed
    score=[long]$finish['score'].Value;rawCompletion=$finish['raw'].Value;miss=[int]$finish['miss'].Value
    perfect=[int]$finish['perfect'].Value;maxPerfect=[int]$finish['maxPerfect'].Value;bad=[int]$finish['bad'].Value
    finalFast=if ($finish['fast'].Success) {[int]$finish['fast'].Value}
    finalLate=if ($finish['late'].Success) {[int]$finish['late'].Value}
    sampledEarly=$timing.sampledEarly;sampledLate=$timing.sampledLate
    sessionId=$finish['session'].Value;revision=[long]$finish['revision'].Value;sceneGeneration=[long]$finish['scene'].Value
    playKeysBound=$keysBound
    paired=$pairs;associated=$timing.associated;timed=$timing.timed;uncalibrated=$timing.uncalibrated
    nonTiming=$timing.nonTiming;invalid=$timing.invalid;absoluteMilliseconds=$timing.absoluteMilliseconds
}
