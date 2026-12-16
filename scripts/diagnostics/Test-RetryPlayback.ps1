#requires -Version 7.2
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'RetryPlayback.ps1')
$start=[DateTimeOffset]::Parse('2026-12-16T00:00:00Z')
function New-ClockLine([int]$Tick, [double]$Seconds, [hashtable]$Fields=@{}) {
    $row=@{sessionId='session';runId='new';chartId='chart';controlGeneration=3;clockRunId='new';clockGeneration=3
        sceneGeneration=4;LoadOver=$true;TimeReady=$true;sameRunAndGeneration=$true;paused=$false;playing=$true
        progressSeconds=$Seconds;hostTick=$Tick}
    foreach ($key in $Fields.Keys) {$row[$key]=$Fields[$key]}
    "$($start.AddSeconds($Tick).ToString('O')) [Info] N2StockPlayback SAMPLE $($row | ConvertTo-Json -Compress)"
}
function Read-Fixture($Lines,[DateTimeOffset]$After=$start) {
    Get-RetrySamples $Lines new chart 3 $start $After
}
function Expect-Failure($Lines,$Pattern) {
    try {$null=Read-Fixture $Lines} catch {
        if ($_.Exception.Message -like $Pattern) {return}
        throw
    }
    throw "Missing rejection $Pattern"
}
$intro=New-ClockLine 1 -2
$one=New-ClockLine 5 1
$two=New-ClockLine 22 18
$paused=New-ClockLine 6 0 @{playing=$false;paused=$true}
$focus="$($start.ToString('O')) [Debug] Input source comparison: {""application.isFocused"":""false"",""eventSystem.isFocused"":""true""}"
$old="$($start.AddMinutes(-1).ToString('O')) [Debug] Input source comparison: {""application.isFocused"":""false""}"
if (!(Test-RetryProgress @(Read-Fixture @($intro,$one,$two)) 18)) {throw 'Advancing clock missed.'}
if (Test-RetryProgress @(Read-Fixture @($intro,$two)) 2) {throw 'Countdown counted as gameplay.'}
if (Test-RetryProgress @(Read-Fixture @($one,$one)) 1) {throw 'Duplicate host tick counted.'}
if (Test-RetryProgress @(Read-Fixture @($two,$one)) 1) {throw 'Reversed clock counted.'}
if (Test-RetryProgress @(Read-Fixture @($one,$two) $start.AddSeconds(5)) 1) {throw 'Old sample counted after resume.'}
foreach ($invalid in @(@{runId='old'},@{controlGeneration=2},@{chartId='elsewhere'},@{clockRunId='old'},
    @{clockGeneration=2},@{sameRunAndGeneration=$false},@{LoadOver=$false},@{TimeReady=$false},@{playing=$false},
    @{progressSeconds='18'},@{progressSeconds=$null},@{progressSeconds=$true})) {
    if (Test-RetryProgress @(Read-Fixture @($one,(New-ClockLine 22 18 $invalid))) 2) {throw 'Invalid sample counted.'}
}
Expect-Failure @($one,(New-ClockLine 22 18 @{sessionId='another'})) '*session or scene*'
Expect-Failure @($one,(New-ClockLine 22 18 @{sceneGeneration=5})) '*session or scene*'
Expect-Failure @($focus,$paused) '*Application.isFocused=false*'
Expect-Failure @($old,$paused) '*No recent Unity focus*'
Expect-Failure @($focus,(New-ClockLine 41 18 @{paused=$true})) '*No recent Unity focus*'
Expect-Failure @($focus.Replace('"application.isFocused":"false",',''),$paused) '*No recent Unity focus*'
'PASS retry clock, pause, focus freshness, session, scene, generation and resume boundaries'
