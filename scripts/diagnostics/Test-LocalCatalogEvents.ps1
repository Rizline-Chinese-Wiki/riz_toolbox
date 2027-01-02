#requires -Version 7.2
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'LocalCatalogEvents.ps1')
. (Join-Path $PSScriptRoot 'StandardPlayerMods.ps1')
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')

& {
    $runs=@(('1'*32),('2'*32))
    $armed=[pscustomobject]@{Owner='riz.background-play';Sequence=1;Line='armed'
        Message='[riz.background-play] Background play armed for the next focus loss during a chart.'}
    $miss='1 associated returns, sampled early 0, late 0, 0 timed, 0 uncalibrated. Final Fast/Late unavailable. 1 non-timing, 0 invalid. Absolute ms unavailable.'
    $reports=@(foreach ($i in 0,1) {
        [pscustomobject]@{Owner='sample.judgement-analysis';Sequence=2+$i;Line=$runs[$i]
            Message="[sample.judgement-analysis] Judgement analysis $($runs[$i]): $miss"}
    })
    $foreign=$reports[1].PSObject.Copy()
    $foreign.Owner='unrelated'
    $rows=@($armed,$reports[0],$foreign,$reports[1])
    if (((Confirm-PlayerReports $rows $runs) -join ',') -cne "armed,$($runs -join ',')") {
        throw 'Player report attribution failed.'
    }
    foreach ($body in @(
        '1 associated returns, 0 timed'
        $miss.Replace('1 non-timing','0 non-timing')
        $miss.Replace('ms unavailable.','ms [0,30) / [30,60) / [60,90) / [90,+inf): 0 / 0 / 0 / 0')
    )) {
        $bad=$reports[1].PSObject.Copy()
        $bad.Message=$bad.Message.Replace($miss,$body)
        try {
            $null=Confirm-PlayerReports @($armed,$reports[0],$bad) $runs
            throw 'Accepted invalid LOCAL judgement evidence.'
        } catch {
            if ($_.Exception.Message -cnotmatch '^(Malformed judgement report|Report contains contradictory judgement counts|Millisecond distribution contradicts)') {throw}
        }
    }
    # A self-consistent distribution can be valid for Creator but impossible on this Player.
    $raw=$reports[1].PSObject.Copy()
    $raw.Message=$raw.Message.Replace('0 uncalibrated','1 uncalibrated').Replace('1 non-timing','0 non-timing')
    $null=Confirm-PlayerReports @($armed,$reports[0],$raw) $runs
    $raw.Message=$raw.Message.Replace('0 timed, 1 uncalibrated','1 timed, 0 uncalibrated')
    $raw.Message=$raw.Message.Replace('ms unavailable.','ms [0,30) / [30,60) / [60,90) / [90,+inf): 1 / 0 / 0 / 0')
    try {
        $null=Confirm-PlayerReports @($armed,$reports[0],$raw) $runs
        throw 'Accepted a millisecond distribution from a raw-only source.'
    } catch {
        if ($_.Exception.Message -cnotlike 'Steam 27110683 cannot supply calibrated*') {throw}
    }
    foreach ($invalid in @(@(0,1,2),@(0,1,1),@(0,3,1),@(0,0,1,3),@(0,1,3,3),@(1,3))) {
        try {
            $null=Confirm-PlayerReports $rows[$invalid] $runs
            throw 'Incorrect Player reports accepted.'
        } catch {
            if ($_.Exception.Message -cnotmatch '^(Expected one background-play|Judgement report came)') { throw }
        }
    }
    $interrupted='3'*32
    $middle=$reports[0].PSObject.Copy()
    $middle.Message=$middle.Message.Replace($runs[0],$interrupted)
    $middle.Line=$interrupted
    $middle.Sequence=3
    $reports[1].Sequence=4
    $three=@($armed,$reports[0],$middle,$reports[1])
    if (((Confirm-PlayerReports $three $runs $interrupted) -join ',') -cne "armed,$($runs[0]),$interrupted,$($runs[1])" -or
        ((Confirm-PlayerReports $rows $runs $interrupted) -join ',') -cne "armed,$($runs -join ',')") {
        throw 'Interrupted attempt was not scoped to the two completed attempts.'
    }
    foreach ($invalid in @(@(0,2,3),@(0,1,2),@(0,1,2,2,3),@(0,1,3,2))) {
        try {
            $null=Confirm-PlayerReports $three[$invalid] $runs $interrupted
            throw 'Incorrect interrupted reports accepted.'
        } catch {
            if ($_.Exception.Message -cnotmatch '^(Expected one background-play|Judgement report came)') { throw }
        }
    }
    'PASS Player report attribution, timing evidence and optional interrupted judgement report'
}

& {
    $runs=@(('1'*32),('2'*32))
    $tag='a'*32
    $events=@(foreach ($i in 0,1) {
        $id=$runs[$i]
        $rev=13+10*$i
        $offset=10*$i
        $mod='riz.practice-tools'
        $probe='fixture.local-catalog'
        [pscustomobject]@{Owner=$probe; Sequence=$offset+2; Line='live'; Message="[$probe] $tag practice sample $id playing"}
        [pscustomobject]@{Owner=$mod; Sequence=$offset+3; Line='receipt'; Message="[$mod] Practice pause confirmed $id Miss 1"}
        [pscustomobject]@{Owner=$probe; Sequence=$offset+5; Line='owner'; Message="[$probe] $tag practice owner $id $rev"}
        [pscustomobject]@{Owner=$probe; Sequence=$offset+6; Line='paused'; Message="[$probe] $tag practice sample $id paused"}
        [pscustomobject]@{Owner=$mod; Sequence=$offset+7; Line='text'; Message="[$mod] Practice pause text $id $rev"}
        [pscustomobject]@{Owner=$probe; Sequence=$offset+8; Line='resume'; Message="[$probe] $tag resume requested $id 1"}
        [pscustomobject]@{Owner=$probe; Sequence=$offset+10; Line='resumed'; Message="[$probe] $tag practice sample $id resumed"}
    })
    $cycles=@(foreach ($i in 0,1) {
        $id=$runs[$i]
        $base=10*$i
        [pscustomobject]@{kind='RunStarted';runId=$id;sequence=$base+1;revision=$base+11}
        [pscustomobject]@{kind='Paused';runId=$id;sequence=$base+4;revision=$base+13}
        [pscustomobject]@{kind='Resumed';runId=$id;sequence=$base+9;revision=$base+14}
    })
    if (@(Confirm-PracticeReports $events $runs $tag $cycles).Count -ne 14) { throw 'Missing valid practice pair.' }
    foreach ($failure in 'missing','duplicate','foreign','stale','unrelated','order','hud','cleanup',
            'missingResume','earlyResume','otherRun','otherPause','duplicatePause',
            'missingHud','wrongPhase','wrongHudRun','lateHud','secondOwner') {
        $bad=@($events | ForEach-Object { $_.PSObject.Copy() })
        $state=@($cycles | ForEach-Object { $_.PSObject.Copy() })
        switch ($failure) {
            'missing'   { $bad=$bad[0..11+13] }
            'duplicate' { $bad+=$bad[1] }
            'foreign'   { $bad[4].Owner='unrelated' }
            'stale'     { $bad[11].Message=$bad[11].Message.Replace(' 23',' 13') }
            'unrelated' { $bad[11].Message=$bad[4].Message }
            'order'     { $bad[12].Sequence=1 }
            'missingHud'{ $bad=$bad[0..12] }
            'wrongPhase'{ $bad[3].Message=$bad[3].Message.Replace('paused','playing') }
            'wrongHudRun'{ $bad[13].Message=$bad[6].Message }
            'lateHud'   { $state[2].sequence=10 }
            'secondOwner'{ $bad+=[pscustomobject]@{Owner=$null; Message='HUD section fixture.local-catalog/combo failed.'} }
            'hud'       { $bad+=[pscustomobject]@{Owner=$null; Message='Original gameplay HUD unavailable.'} }
            'cleanup'   { $bad+=[pscustomobject]@{Owner=$null; Message='Original gameplay HUD cleanup failed.'} }
            'missingResume' { $state=$state[0..4] }
            'earlyResume'   { $state[2].sequence=6 }
            'otherRun'      { $state[2].runId=$runs[1] }
            'otherPause'    { $state[4].revision=22 }
            'duplicatePause'{ $state+=$state[4] }
        }
        try {
            $null=Confirm-PracticeReports $bad $runs $tag $state
            throw "Incorrect practice evidence accepted for $failure."
        } catch {
            if ($_.Exception.Message -cnotmatch '^Practice ') { throw }
        }
    }
    'PASS Practice receipts, independent owner, exact pause revision, HUD and resume order'
}

# A Steam URL handler can still be running after the game has exited. Do
# not query the developer's real Steam client or start one from this test.
& {
    function Get-ItemPropertyValue { param($LiteralPath, $Name, $ErrorAction)
        if ($Name -cne 'pid' -or $LiteralPath -cne 'HKCU:\Software\Valve\Steam\ActiveProcess') {throw 'Unexpected client query.'}
        $registered
    }
    function Get-Process { param($Name, $ErrorAction)
        if ($Name -cne 'steam') {throw 'Unexpected process query.'}
        [pscustomobject]@{Id=104}
    }
    foreach ($registered in $null,0,103) {
        try { Assert-IsolatedSteamClient; throw 'Inactive Steam client accepted.' }
        catch { if ($_.Exception.Message -notlike 'Start the Steam client*') { throw } }
    }
    $registered=104
    Assert-IsolatedSteamClient
    'PASS isolated desktop requires a registered running Steam client'
}

$session='20261218T005004667Z-' + ('a' * 32)
$tag='b' * 32
$root=Join-Path ([IO.Path]::GetTempPath()) ("riz-local-events-"+[guid]::NewGuid().ToString('N'))
$directory=Join-Path $root "diagnostics/$session"
$one=Join-Path $directory 'events-000001.jsonl'
$two=Join-Path $directory 'events-000002.jsonl'
function New-FixtureEvent([int]$Index, [string]$Text, [string]$Source='fixture.local-catalog', [string]$Run=$session) {
    [ordered]@{sequence=$Index;sessionId=$Run;timestamp='2026-12-18T00:50:45.5378773+00:00';level='Info'
        context=@{pluginId=$Source};eventCode='log';message="[fixture.local-catalog] $tag $Text"} | ConvertTo-Json -Compress
}
try {
    $null=New-Item -Path $directory -ItemType Directory -Force
    & {
        # Publish on the first missed read without timers, jobs or a player.
        $source="$root/status.json"
        $copy="$root/latest.json"
        $json='{"processResources":{"processId":123},"diagnostics":{"SessionId":"'+$session+'"}}'
        $locked=$null
        function Start-Sleep([int]$Milliseconds) {
            if ($locked -and $locked.CanRead) { $locked.Dispose(); return }
            if ([IO.File]::Exists($source)) { throw 'Retried a non-transient status error.' }
            [IO.File]::WriteAllText($source,$json+"`r`n",[Text.UTF8Encoding]::new($true))
        }
        if ($null -ne (Read-Status $source) -or [IO.File]::Exists($source)) { throw 'A normal poll waited for status.' }
        Read-Status $source -Wait -CopyTo $copy
        if ((Get-FileHash -LiteralPath $source).Hash -cne (Get-FileHash -LiteralPath $copy).Hash -or
            (Read-Status $copy).diagnostics.SessionId -cne $session) { throw 'Lost the original host status.' }
        if ($IsWindows) {
            $locked=[IO.File]::Open($source,'Open','Read','None')
            try {
                $status=Read-Status $source -Wait
                if ($locked.CanRead -or $status.processResources.processId -ne 123) { throw 'Missed a transient sharing violation.' }
            } finally { $locked.Dispose() }
        }
        [IO.File]::WriteAllText($source,'{}')
        try {
            Read-Status $source -Wait -CopyTo $copy
            throw 'Existing status evidence overwritten.'
        } catch [IO.IOException] { }
        if ((Read-Status $copy).processResources.processId -ne 123) { throw 'Replaced the saved snapshot.' }
        'PASS LOCAL transient status read, exact snapshot and write error propagation'
    }
    # No game, window, desktop or input is created in CI. A missing player
    # must never fall back to the caller's desktop.
    $desktop=[RizControlProbeWindow]::new()
    try {
        if ($desktop.HasPlayer($PID) -or [RizControlProbeWindow]::RequestClose($PID,$desktop)) {
            throw 'An unused test desktop matched a process.'
        }
        try {
            $null=$desktop.StartLocalTest($directory,@('--riztoolbox-local-fixture='+$tag))
            throw 'Missing test player accepted.'
        } catch {
            if ($_.Exception.GetBaseException().Message -notlike 'Use a LOCAL test fixture*') {throw}
        }
        try {
            $null=$desktop.StartPlayerTest($directory,"$directory/player.log")
            throw 'Missing standard player accepted.'
        } catch {
            if ($_.Exception.GetBaseException().Message -notlike 'Use a Player test fixture*') {throw}
        }
        try {
            $null=$desktop.StartPlayerTest($directory,'player.log')
            throw 'Relative Player log accepted.'
        } catch {
            if ($_.Exception.GetBaseException().Message -notlike 'Expected a new isolated Player log*') {throw}
        }
        foreach ($settings in $false,$true) {
            try {
                $null=$desktop.StartReloadTest($directory,"$directory/player.log",$tag,$settings)
                throw 'Missing reload player accepted.'
            } catch {
                if ($_.Exception.GetBaseException().Message -notlike 'Use a reload test fixture*') {throw}
            }
        }
        foreach ($badTag in '',('0' * 32),'--logFile') {
            try {
                $null=$desktop.StartReloadTest($directory,"$directory/player.log",$badTag,$true)
                throw 'Invalid reload fixture accepted.'
            } catch {
                if ($_.Exception.GetBaseException().Message -notlike 'Expected an isolated reload log*') {throw}
            }
        }
    } finally { $desktop.Dispose() }
    if ($desktop.HasPlayer($PID)) { throw 'Disposed test desktop still matched a window.' }
    'PASS isolated LOCAL player ownership and missing executable refusal'
    New-FixtureEvent 1 'finished background unavailable: another owner' | Set-Content -LiteralPath $one
    $early=@(Read-LocalFixtureEvents $root $session $tag)
    foreach ($target in 'waiting','selected') {
        if (Test-LocalFixtureProgress @() $target) { throw 'Empty log marked ready.' }
        try {
            $null=Test-LocalFixtureProgress $early $target
            throw 'Early finish ignored.'
        } catch {
            if ($_.Exception.Message -cne "LOCAL fixture ended before $target. $($early[0].Line)") { throw }
        }
    }
    'PASS early LOCAL refusal retains the first error before folder import or selection'
    @(
        New-FixtureEvent 1 'waiting for folder import'
        New-FixtureEvent 2 'selected'
        New-FixtureEvent 3 'running run1'
        New-FixtureEvent 4 'resume requested run1 1'
    ) | Set-Content -LiteralPath $one -Encoding utf8
    @(
        New-FixtureEvent 5 'running other' 'foreign'
        New-FixtureEvent 6 'running other' 'fixture.local-catalog' 'different-session'
        New-FixtureEvent 7 'resume requested run1 2'
        '{"message":"[fixture.local-catalog] '+$tag+' finished mat'
    ) | Set-Content -LiteralPath $two -Encoding utf8
    $events=@(Read-LocalFixtureEvents $root $session $tag)
    if (Test-LocalFixtureProgress @($events[0]) selected) { throw 'Folder wait marked selected.' }
    if (($events.Sequence -join ',') -cne '1,2,3,4,7' -or ($events.Kind -join ',') -cne 'waiting,selected,running,resume,resume' -or
        @($events | Where-Object Kind -cin 'running','resume').Count -ne 3) { throw 'Incorrect marker history across files.' }
    if ($events[0].Line -cne "2026-12-18T00:50:45.5378773+00:00 [Info] [fixture.local-catalog] $tag waiting for folder import") {
        throw 'Wrong timestamp or event text.'
    }
    @(
        New-FixtureEvent 7 'resume requested run1 2'
        New-FixtureEvent 8 'finished matched'
    ) | Set-Content -LiteralPath $two -Encoding utf8
    $events=@(Read-LocalFixtureEvents $root $session $tag)
    if ($events.Count -ne 6 -or $events[-1].Kind -cne 'finished') { throw 'Completed record not observed.' }
    if (!(Test-LocalFixtureProgress $events selected)) { throw 'Completed selection was missed.' }
    $entry = [ordered]@{sequence=9; sessionId=$session; timestamp='2026-12-18T00:50:46.1234567+00:00'
        level='Info'; eventCode='log'; message='LOCAL transition stage=menu elapsedMs=20.13 allocated=128 images=1 publicationChecks=2 nativeVerifyMs=1.25'}
    $entry | ConvertTo-Json -Compress | Add-Content -LiteralPath $two
    $entry.sequence=10
    $entry.context=@{pluginId='foreign'}
    $entry | ConvertTo-Json -Compress | Add-Content -LiteralPath $two
    $entry.sequence=11
    $entry.sessionId='different-session'
    $entry.Remove('context')
    $entry | ConvertTo-Json -Compress | Add-Content -LiteralPath $two
    Export-LocalSessionLog $root $session $root
    $transitions = @(Get-Content -LiteralPath "$root/transition.log")
    # Four messages in the first segment, two completed messages in the
    # second, then one host timing and one plugin timing (trace only).
    if ($transitions.Count -ne 1 -or $transitions[0] -cne "2026-12-18T00:50:46.1234567+00:00 [Info] $($entry.message)" -or
        @(Get-Content -LiteralPath "$root/trace.log").Count -ne 8) { throw 'Session trace lost records or mixed sessions.' }
    New-FixtureEvent 7 'running repeated' | Add-Content -LiteralPath $two
    try { $null=Read-LocalFixtureEvents $root $session $tag; throw 'Duplicate marker accepted.' }
    catch { if ($_.Exception.Message -notlike 'Out-of-order LOCAL*') {throw} }
    'PASS LOCAL markers across two files, unrelated rows, partial writes and duplicate sequences'
} finally {
    foreach ($item in $one,$two,"$root/status.json","$root/latest.json","$root/trace.log","$root/transition.log",$directory,(Join-Path $root 'diagnostics'),$root) {
        if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item -ErrorAction Stop }
    }
}
