#requires -Version 7.2
# Parse one JudgementAnalysis summary after the caller has matched its run.
[CmdletBinding()]
param([Parameter(Mandatory)][AllowEmptyString()][string]$Summary)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$format='^(?<count>\d+) associated returns, sampled (?:early (?<early>\d+), late (?<late>\d+)|early/late unavailable), '+
    '(?<timed>\d+) timed, (?<unknown>\d+) uncalibrated\. Final (?:Fast (?<fast>\d+), Late (?<finalLate>\d+)|Fast/Late unavailable)\. '+
    '(?<nonTiming>\d+) non-timing, (?<invalid>\d+) invalid\. Absolute ms (?:unavailable\.|'+
    '\[0,30\) / \[30,60\) / \[60,90\) / \[90,\+inf\): (?<b0>\d+) / (?<b1>\d+) / (?<b2>\d+) / (?<b3>\d+))\s*$'
if ($Summary -cnotmatch $format) {throw 'Malformed judgement report.'}
$timing=$Matches
$timed=[int]$timing.timed
$unknown=[int]$timing.unknown
$nonTiming=[int]$timing.nonTiming
$invalid=[int]$timing.invalid
$observations=[int]$timing['count']
if (!$observations -or ($timed+$unknown+$nonTiming+$invalid) -ne $observations) {
    throw 'Report contains contradictory judgement counts.'
}
if ($timing.ContainsKey('b0') -ne ($timed -gt 0)) {throw 'Millisecond distribution contradicts the timed count.'}
$counts=$null
if ($timed) {
    $counts=@(0..3 | ForEach-Object { [int]$timing["b$_"] })
    if (($counts | Measure-Object -Sum).Sum -ne $timed) {throw 'Millisecond bins do not sum to the timed count.'}
}
[pscustomobject][ordered]@{
    finalFast=if ($timing.ContainsKey('fast')) {[int]$timing.fast}
    finalLate=if ($timing.ContainsKey('finalLate')) {[int]$timing.finalLate}
    sampledEarly=if ($timing.ContainsKey('early')) {[int]$timing.early}
    sampledLate=if ($timing.ContainsKey('late')) {[int]$timing.late}
    associated=$observations;timed=$timed;uncalibrated=$unknown;nonTiming=$nonTiming;invalid=$invalid
    absoluteMilliseconds=$counts
}
