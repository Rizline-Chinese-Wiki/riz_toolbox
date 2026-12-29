#requires -Version 7.2
# Read SDK sample reports or confirmed LOCAL windows without sending any commands.
[CmdletBinding(DefaultParameterSetName='Game')]
param(
    [Parameter(Mandatory,ParameterSetName='Game')][string]$GameDirectory,
    [Parameter(Mandatory,ParameterSetName='File')][string]$LogPath,
    [ValidatePattern('^[a-f0-9]{32}$')][string]$RunId,
    [switch]$RequireClear, [switch]$RequireKeys, [switch]$Local, [switch]$PlayKeys, [switch]$Json
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($PlayKeys -and ($Local -or $RunId -or $RequireClear -or $RequireKeys)) {
    throw 'PlayKeys cannot be combined with Local, RunId, RequireClear or RequireKeys.'
}
if ($Local -and ($RunId -or $RequireClear -or $RequireKeys)) {
    throw 'RunId, RequireClear and RequireKeys apply only to official charts.'
}
$fromGame=$PSCmdlet.ParameterSetName -eq 'Game'
if ($fromGame) {
    $log=Join-Path $GameDirectory 'BepInEx/RizToolbox/toolbox.log'
    $files=@("$log.3","$log.2","$log.1",$log) | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf}
    if (!(Test-Path -LiteralPath $log -PathType Leaf)) {throw "Missing toolbox.log under $GameDirectory."}
} else {
    $files=@($LogPath)
}

# Keep only the current session and the small subset used by the report.
# Share deletion so rotating logs never wait for this reader.
$rows=[Collections.Generic.List[string]]::new()
$session=$false
$info='^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{7}\+00:00 \[Info\] '
$runtimeStart=$info+'Runtime mode (?:Standard|Developer); full tick audit='
$keyPrefix=$info+'\[sample\.play-keys\] (PlayKeys(?:Retry)? .*)$'
foreach ($file in $files) {
    $path=(Resolve-Path -LiteralPath $file).ProviderPath
    $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
    try {
        $reader=[IO.StreamReader]::new($stream)
        try {
            while ($null -ne ($text=$reader.ReadLine())) {
                # Bootstrap logs the mode before profile selection. A slow or failed start
                # invalidates the previous session even if the new header never arrives.
                if ($text -cmatch $runtimeStart) {
                    $session=$false
                    $rows.Clear()
                } elseif ($text -cmatch '^\S+ \[Info\] RizToolbox .* starting;') {
                    $session=if ($PlayKeys) {
                        $text -cmatch ($info+'RizToolbox 0\.4\.0 starting; adapter profile steam-27110683; diagnostic session [0-9]{8}T[0-9]{9}Z-[0-9a-f]{32}\. ?$')
                    } else { $text -cmatch 'RizToolbox 0\.4\.0 starting; adapter profile steam-27110683; diagnostic session \S+\.' }
                    $rows.Clear()
                } elseif ($PlayKeys) {
                    if ($text -cmatch $keyPrefix) { $rows.Add($Matches[1].TrimEnd(' ')) }
                } elseif ($Local) {
                    if ($text -cmatch '^\S+ \[Info\] LocalResultDisplayed (.*)$') { $rows.Add($Matches[1]) }
                } elseif ($text -cmatch '^\S+ \[Info\] (Observed game event game\.run\.(started|finished):|Observed lifecycle RunEnded:|\[sample\.(live-info|judgement-analysis|hook-monitor|play-keys)\])') {
                    $rows.Add($text)
                }
            }
        } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
if (!$session) {throw 'No complete 0.4.0 session header for Steam 27110683. Provide a log including startup.'}
if ($PlayKeys) {
    if (!$rows.Count) {throw 'No PlayKeys key events in the latest session.'}
    $press='^PlayKeys key=(?<key>F6|F7) action=(?<action>[A-Za-z]+) run=(?<run>[0-9a-f]{32}|-) request=(?<id>[0-9a-f]{32}|-) '+
        'stage=(?<stage>ignored|rejected|accepted|completed)(?<detail>.*)$'
    $ignored='^ reason=(?:(?<reason>Pending|Focus|NoRun) error=-|(?<reason>StateUnavailable) error=(?<error>[A-Z][A-Za-z0-9]*))$'
    # A successful dispatch does not establish a later change of scene or run.
    $receipt='^ state=(?:(?<state>Succeeded) dispatched=True immediate=(?<immediate>True|False|-) error=-|'+
        '(?<state>Rejected|Cancelled|Unknown) dispatched=- immediate=- error=(?<error>[A-Z][A-Za-z0-9]*))$'
    # The first new run is an observation, independent of the command's receipt.
    $part='(?!\.{1,2}(?:/|$))[A-Za-z0-9_.-]{1,128}'
    $localChart="riztoolbox\.local/$part/$part/chart/$part"
    $retry='^PlayKeysRetry request=(?<id>[0-9a-f]{32}) run=(?<run>[0-9a-f]{32}) stage='+
        '(?:bound paused=(?<paused>True|False) levelOver=(?<over>True|False)|observed) '+
        'session=(?<session>[0-9a-f]{32}|-) revision=(?<revision>[1-9][0-9]{0,18}|-)'+
        '(?: nextRun=(?<next>[0-9a-f]{32}) nextRunMs=(?<ms>0|[1-9][0-9]{0,4}))? chart=(?<chart>chart\.[A-Za-z0-9_.-]{1,122}|'+$localChart+'|-)$'
    $latestRetry=$null
    $origin=$null
    $commands=@{}
    $events=@(foreach ($line in $rows) {
        if ($line.StartsWith('PlayKeysRetry ',[StringComparison]::Ordinal)) {
            if ($line -cnotmatch $retry) {throw 'Malformed PlayKeys retry observation.'}
            $e=$Matches
            $item=$latestRetry
            if (!$item -or $item.requestId -cne $e.id -or $item.runId -cne $e.run) {
                throw 'Unmatched or superseded PlayKeys retry observation.'
            }
            [long]$revision=0
            if ($e.revision -cne '-' -and ![long]::TryParse($e.revision,[ref]$revision)) {
                throw 'Invalid PlayKeys lifecycle revision.'
            }
            if ($e.ContainsKey('paused')) {
                if ($item.stage -cne 'accepted' -or $null -ne $item.paused -or $e.ContainsKey('next') -or
                    ($e.session -ceq '-') -ne ($revision -eq 0) -or ($revision -eq 0 -and $e.chart -cne '-')) {
                    throw 'Invalid or duplicate PlayKeys retry context.'
                }
                $item.paused=[bool]::Parse($e.paused)
                $item.levelOver=[bool]::Parse($e.over)
                if ($revision -gt 0) { $origin=$e }
            } else {
                if (!$origin -or !$e.ContainsKey('next') -or $origin.session -cne $e.session -or
                    $revision -le [long]$origin.revision -or $e.next -ceq $e.run -or [int]$e.ms -gt 60000) {
                    throw 'Invalid PlayKeys retry run or session.'
                }
                $item.nextRunId=$e.next
                $item.nextRunMs=[int]$e.ms
                if ($origin.chart -cne '-' -and $e.chart -cne '-') {
                    $item.sameChart=[string]::Equals($origin.chart,$e.chart,[StringComparison]::Ordinal)
                }
                $latestRetry=$null
                $origin=$null
            }
            continue
        }
        if ($line -cnotmatch $press) {throw 'Malformed PlayKeys event.'}
        $e=$Matches
        $skipped=$e.stage -ceq 'ignored'
        $issued=$e.stage -cin 'accepted','completed'
        $actions=if ($e.key -ceq 'F7') {'Retry'} elseif ($skipped) {'Toggle'} else {'Pause','Resume'}
        if ($e.action -cnotin $actions -or ($e.run -ceq '-') -ne $skipped -or ($e.id -cne '-') -ne $issued) {
            throw 'Invalid PlayKeys action or identity.'
        }
        if ($e.stage -ceq 'completed') {
            $item=$commands[$e.id]
            if (!$item -or $item.stage -cne 'accepted' -or $item.runId -cne $e.run -or
                $item.key -cne $e.key -or $item.action -cne $e.action) {throw 'Unmatched or duplicate PlayKeys completion.'}
            if ($e.detail -cnotmatch $receipt) {throw 'Invalid PlayKeys receipt.'}
            $item.stage='completed'
            $item.state=$Matches.state
            $item.error=$Matches['error']
            if ($item.state -ceq 'Succeeded') {
                $item.dispatched=$true
                if ($Matches.immediate -cne '-') { $item.immediate=[bool]::Parse($Matches.immediate) }
            } elseif ($latestRetry -and $latestRetry.requestId -ceq $e.id) {
                # Keep prior observations, but do not attribute a later manual start to a failed request.
                $latestRetry=$null
                $origin=$null
            }
            continue
        }
        $item=[pscustomobject][ordered]@{
            key=$e.key;action=$e.action;runId=if (!$skipped) {$e.run};requestId=if ($issued) {$e.id}
            stage=$e.stage;reason=$null;state=$null;dispatched=$null;immediate=$null;error=$null
            paused=$null;levelOver=$null;nextRunId=$null;nextRunMs=$null;sameChart=$null
        }
        if ($skipped) {
            if ($e.detail -cnotmatch $ignored) {throw 'Invalid PlayKeys ignore reason.'}
            $item.reason=$Matches.reason
            $item.error=$Matches['error']
        } elseif ($issued) {
            if ($e.detail -or $commands.ContainsKey($e.id)) {throw 'Invalid or duplicate PlayKeys acceptance.'}
            $commands[$e.id]=$item
            # A newly accepted F6 or F7 supersedes the last observation. A refusal does not.
            $latestRetry=if ($e.key -ceq 'F7') { $item }
            $origin=$null
        } else {
            if ($e.detail -cnotmatch '^ error=([A-Z][A-Za-z0-9]*)$') {throw 'Invalid PlayKeys rejection.'}
            $item.error=$Matches[1]
        }
        $item
    })
    if ($Json) { ConvertTo-Json -InputObject $events } else { $events }
    return
}
if ($Local) {
    # RunGeneration belongs to the LOCAL registry. It can skip generations and
    # does not identify an official lifecycle event or imply that a retry ran.
    if (!$rows.Count) {throw 'No confirmed LOCAL result window in the latest session.'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $results=@(foreach ($line in $rows) {
        $r=ConvertFrom-Json -InputObject $line -NoEnumerate
        if ($r -isnot [pscustomobject]) {throw 'Invalid LOCAL window identity.'}
        foreach ($key in 'localSessionId','RunGeneration','SongRevision','windowId','surface') {
            if ($null -eq $r.PSObject.Properties[$key]) {throw 'Invalid LOCAL window identity.'}
        }
        if ($r.localSessionId -isnot [string] -or $r.localSessionId -cnotmatch '^[0-9a-f]{32}\z' -or
            $r.RunGeneration -isnot [long] -or $r.RunGeneration -lt 1 -or
            $r.SongRevision -isnot [long] -or $r.SongRevision -lt 1 -or
            $r.surface -isnot [string] -or $r.surface -cne 'LevelOverControl.SetDetails' -or
            $r.windowId -isnot [string]) {throw 'Invalid LOCAL window identity.'}

        # NativeLocalRunResultSink stamps the displayed page with its generation
        # and the signed, nonzero Unity scene handle. A retry can reuse a scene.
        $page=[regex]::Match($r.windowId,'\ALevelOver/([1-9][0-9]{0,18})/(-?[1-9][0-9]{0,9})\z')
        [int]$scene=0
        if (!$page.Success -or $page.Groups[1].Value -cne $r.RunGeneration.ToString([cultureinfo]::InvariantCulture) -or
            ![int]::TryParse($page.Groups[2].Value,[Globalization.NumberStyles]::AllowLeadingSign,
                [cultureinfo]::InvariantCulture,[ref]$scene)) {throw 'Invalid LOCAL window identity.'}
        foreach ($key in @($r.Song.Namespace,$r.Song.Id,$r.ChartId)) {
            if ($key -isnot [string] -or $key -cnotmatch '^[A-Za-z0-9._-]{1,128}\z') {throw 'Invalid LOCAL chart identity.'}
        }
        foreach ($count in @($r.Perfect,$r.MaxPerfect,$r.Bad,$r.Miss)) {
            if ($count -isnot [long] -or $count -lt 0 -or $count -gt [int]::MaxValue) {throw 'Invalid LOCAL judgement count.'}
        }
        if ($r.Score -isnot [long] -or ($r.RawCompletion -isnot [double] -and $r.RawCompletion -isnot [long]) -or
            ![double]::IsFinite($r.RawCompletion) -or $r.Crashed -isnot [bool] -or $r.Skipped -isnot [bool] -or
            $r.endReason -isnot [string] -or $r.endReason -cnotin 'Unknown','Completed','Failed','Skipped','Aborted') {
            throw 'Invalid LOCAL result fields.'
        }
        if (!$seen.Add("$($r.localSessionId)/$($r.RunGeneration)")) {throw 'Duplicate LOCAL result window.'}
        $r
    })
    if ($Json) { ConvertTo-Json -InputObject $results -Depth 5 } else { $results }
    return
}
$startPattern='game\.run\.started: RunStarted \{ RunId = (?<run>[a-f0-9]{32}), ChartId = (?<chart>.*?), SessionId = (?<session>[a-f0-9]{32}), Revision = (?<revision>\d+), SceneGeneration = (?<scene>\d+) \}\s*$'
$starts=@(for ($index=0;$index -lt $rows.Count;$index++) {
    if ($rows[$index] -cmatch $startPattern -and (!$RunId -or $RunId -ceq $Matches.run)) {
        [pscustomobject]@{index=$index;match=$Matches}
    }
})
if (!$starts.Count) {throw 'No matching official RunStarted in the latest session. Enable LiveInfo, HookMonitor and JudgementAnalysis before playing.'}
$selected=$starts[-1]
$start=$selected.match
$id=$start.run
# Missing metadata is still a new run. Never fall back to a previous chart.
if ($start.chart -and $start.chart -cnotmatch '\Achart\.[A-Za-z0-9_.-]+\z') {throw 'Unrecognized chart ID on the selected run.'}
if (@($starts | Where-Object {$_.match.run -ceq $id}).Count -ne 1) {throw 'Duplicate start for the selected run.'}
# Only the same session's registrations observed before this chart may count.
$lines=@(for ($i=0;$i -lt $rows.Count;$i++) {
    if ($rows[$i] -cmatch '\[sample\.play-keys\]') {
        if ($i -lt $selected.index) {$rows[$i]}
    } elseif ($i -ge $selected.index) { $rows[$i] }
})
$endPattern="Observed lifecycle RunEnded: session=$($start.session); revision=(\d+); sceneGeneration=(\d+); phase=Finished; run=$id;"
$ends=@($lines -cmatch $endPattern)
if ($ends.Count -ne 1) {throw 'Missing or duplicate RunEnded. Finish the chart or select another -RunId.'}
$end=[regex]::Match($ends[0],$endPattern)
$report=& "$PSScriptRoot/diagnostics/Measure-SampleResult.ps1" -Lines $lines -RunId $id -ChartId $start.chart -WithoutKeys:(!$RequireKeys)
if ($report.sessionId -cne $start.session -or $report.revision -le [long]$start.revision -or
    $report.sceneGeneration -lt [long]$start.scene -or $report.revision -ne [long]$end.Groups[1].Value -or
    $report.sceneGeneration -ne [long]$end.Groups[2].Value) {throw 'Start, lifecycle and result identities disagree.'}
if ($RequireClear -and (!$report.completed -or !$report.timed)) {throw 'A stock clear with measured timing is required.'}
if ($Json) { $report | ConvertTo-Json -Depth 5 } else { $report }
