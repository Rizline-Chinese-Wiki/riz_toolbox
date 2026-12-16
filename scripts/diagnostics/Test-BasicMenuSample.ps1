#requires -Version 7.2
# Exercise the comparison gate without loading any game files.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'BasicMenuSample.ps1')
$ids=@('basic.quick-panel','basic.song-scores','basic.theme')
function New-MenuFixture([int]$Revision,[int]$Count) {
    [pscustomobject]@{
        stopped=$false;scene='LevelList';sceneGeneration=7;revision=$Revision
        developer=@{RunId=$null};statusCapture=@{TruncatedValues=0}
        lastCompletedHostTickSequence=100*$Revision;processResources=@{processId=101}
        pluginResources=@(foreach ($id in $ids) {
            [pscustomobject]@{PluginId=$id;Scopes=2;RetainedOwnedResources=$Count;CachedServiceViews=3}
        })
        performance=@{
            SessionId='session';DroppedSeriesSamples=0
            CapturedAtUtc=[DateTimeOffset]::UnixEpoch.AddSeconds(2*$Revision)
            Callbacks=@(foreach ($id in $ids) {
                [pscustomobject]@{Owner=$id;Operation='event:RizToolbox.Sdk.FrameUpdate';TotalSamples=3*$Revision}
            })
        }
    }
}
function Read-Fixture($Fixture) { Get-BasicMenuSample $Fixture 7 $ids }
function Expect-Failure([scriptblock]$Body,[string]$Fragment) {
    try { & $Body } catch {
        if (!$_.Exception.Message.Contains($Fragment)) {throw}
        return
    }
    throw "Expected a rejection for $Fragment."
}
$activation=Read-Fixture (New-MenuFixture 1 3)
$first=Read-Fixture (New-MenuFixture 2 7)
$next=Read-Fixture (New-MenuFixture 3 7)
if (Test-BasicMenuProgress $activation $activation) { throw 'A duplicate snapshot advanced the test.' }
if (!(Test-BasicMenuProgress $activation $first)) { throw 'Frame advancement cannot be conditioned on the expected resource count.' }
Assert-BasicMenuOwnership $first $next $first.owned
$early=New-MenuFixture 2 7
$early.performance.CapturedAtUtc=$activation.captured.AddMilliseconds(999)
if (Test-BasicMenuProgress $activation (Read-Fixture $early)) {throw 'An early result bypassed the polling interval.'}
$idle=New-MenuFixture 2 7
$idle.performance.Callbacks[1].TotalSamples=3
if (Test-BasicMenuProgress $activation (Read-Fixture $idle)) {throw 'One unchanged mod was not detected.'}
$lost=New-MenuFixture 3 7
$lost.performance.Callbacks[1].TotalSamples=1
Expect-Failure { Test-BasicMenuProgress $first (Read-Fixture $lost) } 'Frame counter lost'
Expect-Failure { Assert-BasicMenuOwnership $first $first '' } 'No independent'
Expect-Failure { Assert-BasicMenuOwnership $first $next $activation.owned } 'ownership changed'
foreach ($key in 'Scopes','RetainedOwnedResources','CachedServiceViews') {
    $growth=New-MenuFixture 3 7
    $growth.pluginResources[0].$key++
    Expect-Failure { Assert-BasicMenuOwnership $first (Read-Fixture $growth) '' } 'ownership changed'
}
$ambiguous=New-MenuFixture 2 7
$ambiguous.performance.Callbacks+=$ambiguous.performance.Callbacks[1]
Expect-Failure { Read-Fixture $ambiguous } 'Missing or ambiguous'
$missing=New-MenuFixture 2 7
$missing.pluginResources=$missing.pluginResources[0..1]
Expect-Failure { Read-Fixture $missing } 'Missing or ambiguous'
$other=New-MenuFixture 3 7
$other.sceneGeneration++
Expect-Failure { Read-Fixture $other } 'idle LevelList'
$reset=New-MenuFixture 3 7
$reset.performance.SessionId='new'
Expect-Failure { Test-BasicMenuProgress $first (Read-Fixture $reset) } 'counter reset'
$partial=New-MenuFixture 3 7
$partial.performance.DroppedSeriesSamples++
Expect-Failure { Read-Fixture $partial } 'idle LevelList'
Write-Output 'PASS Basic menu measurements, independent frames, resource growth and session boundaries.'
