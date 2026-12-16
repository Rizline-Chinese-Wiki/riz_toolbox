#requires -Version 7.2
# Match one official result. Raw hit counts and elapsed-time
# measurements are separate. In particular, misses never imply a zero delta.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][AllowEmptyString()][string[]]$Lines,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$RunId,
    [Parameter(Mandatory)][ValidatePattern('^chart\.[A-Za-z0-9_.-]+$')][string]$ChartId,
    [switch]$WithoutKeys
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
function Match-One([string]$Pattern,[string]$Name) {
    $matching=@($Lines -cmatch $Pattern)
    if ($matching.Count -ne 1) { throw "Expected one $Name for $RunId, observed $($matching.Count)." }
    return ,([regex]::Match($matching[0],$Pattern).Groups)
}
$chart=[regex]::Escape($ChartId)
$finish=Match-One ("Observed game event game\.run\.finished: RunFinished \{ RunId = $RunId, ChartId = $chart, " +
    'Score = (?<score>-?\d+), RawCompletion = (?<raw>.+?), Perfect = (?<perfect>\d+), MaxPerfect = (?<maxPerfect>\d+), Bad = (?<bad>\d+), Miss = (?<miss>\d+), ' +
    'Crashed = (?<crash>True|False), Skipped = False, SessionId = (?<session>[a-f0-9]{32}), Revision = (?<revision>\d+), SceneGeneration = (?<scene>\d+), ' +
    'AssociatedWithObservedStart = True, EndReason = (?<reason>Completed|Failed) \}\s*$') 'associated stock result'
$live=Match-One ("\[sample\.live-info\] Final score (?<score>-?\d+), raw completion (?<raw>.+?), run $RunId\.\s*$") 'live display report'
$hooks=Match-One ("\[sample\.hook-monitor\] GetJudge "+$RunId+
    ': (?<before>\d+) before, (?<after>\d+) after, (?<pairs>\d+) paired\. Last invocation \d+\.\s*$') 'hook report'
$timing=Match-One ("\[sample\.judgement-analysis\] Judgement analysis "+$RunId+
    ': (?<count>\d+) associated returns, early (?<early>\d*), late (?<late>\d*), (?<timed>\d+) timed, (?<unknown>\d+) uncalibrated\. '+
    'Absolute ms \[0,30\) / \[30,60\) / \[60,90\) / \[90,\+inf\): (?<b0>\d+) / (?<b1>\d+) / (?<b2>\d+) / (?<b3>\d+)\s*$') 'judgement report'
if ($finish['score'].Value -cne $live['score'].Value -or $finish['raw'].Value -cne $live['raw'].Value) {
    throw 'Sample score or raw completion differs from the observed stock result.'
}
$pairs=[long]$hooks['pairs'].Value
$timed=[long]$timing['timed'].Value
$unknown=[long]$timing['unknown'].Value
$counts=@(0..3 | ForEach-Object { [long]$timing["b$_"].Value })
$observations=[long]$timing['count'].Value
if (!$pairs -or $pairs -ne [long]$hooks['before'].Value -or $pairs -ne [long]$hooks['after'].Value -or
    !$observations -or $observations -gt $pairs -or ($timed+$unknown) -gt $observations -or
    ($counts | Measure-Object -Sum).Sum -ne $timed) {throw 'Unpaired hooks or contradictory judgement counts.'}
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
    runId=$RunId;chartId=$ChartId;endReason=$finish['reason'].Value;completed=$completed
    score=[long]$finish['score'].Value;rawCompletion=$finish['raw'].Value;miss=[int]$finish['miss'].Value
    perfect=[int]$finish['perfect'].Value;maxPerfect=[int]$finish['maxPerfect'].Value;bad=[int]$finish['bad'].Value
    early=if ($timing['early'].Value) {[int]$timing['early'].Value}
    late=if ($timing['late'].Value) {[int]$timing['late'].Value}
    sessionId=$finish['session'].Value;revision=[long]$finish['revision'].Value;sceneGeneration=[long]$finish['scene'].Value
    playKeysBound=$keysBound
    paired=$pairs;associated=$observations;timed=$timed;uncalibrated=$unknown;absoluteMilliseconds=$counts
}
