#requires -Version 7.2
# A restart reports Playing during its countdown, including when the original
# controller will pause at time zero. Observe only. Do not send Resume.
function Get-RetrySamples {
    param([string[]]$Lines, [string]$Run, [string]$Chart, [long]$Generation,
        [DateTimeOffset]$Since, [DateTimeOffset]$After = [DateTimeOffset]::MinValue)
    if (!$Run -or !$Chart -or $Generation -le 0 -or $Since -eq [DateTimeOffset]::MinValue) {
        throw 'Missing retry observation identity.'
    }
    $focus=$null
    $first=$null
    foreach ($line in $Lines) {
        if ($line -cnotmatch '^\S+ .*?(Input source comparison: |N2StockPlayback SAMPLE )(\{.*\})\s*$') {continue}
        $kind=$Matches[1]
        $json=$Matches[2]
        $at=[DateTimeOffset]::Parse($line.Split(' ',2)[0], [Globalization.CultureInfo]::InvariantCulture)
        if ($at -lt $Since) {continue}
        $s=$json | ConvertFrom-Json
        if ($kind -ceq 'Input source comparison: ') {
            $focus=$null
            if ($s.PSObject.Properties['application.isFocused'] -and $s.'application.isFocused' -cin 'true','false') {
                $focus=@{time=$at;focused=$s.'application.isFocused'}
            }
            continue
        }
        if ($at -le $After -or $s.runId -cne $Run -or $s.chartId -cne $Chart -or $s.controlGeneration -ne $Generation) {continue}
        if ($s.paused -eq $true) {
            $reason='No recent Unity focus sample.'
            if ($focus -and $at -ge $focus.time -and ($at-$focus.time).TotalSeconds -le 35) {
                $reason="Recent Application.isFocused=$($focus.focused) at $($focus.time.ToString('O'))."
            }
            throw "Stock playback paused before the restarted clock was confirmed. $reason Keep the game in front. No automatic Resume was sent."
        }
        if (!$s.sessionId -or $s.sceneGeneration -le 0 -or $s.clockRunId -cne $Run -or $s.clockGeneration -ne $Generation -or
            $s.sameRunAndGeneration -ne $true -or $s.paused -ne $false -or $s.playing -ne $true -or
            !$s.LoadOver -or !$s.TimeReady -or $s.progressSeconds -isnot [ValueType] -or $s.progressSeconds -is [bool] -or
            ![double]::IsFinite($s.progressSeconds) -or $s.progressSeconds -le 0 -or $s.hostTick -le 0) {continue}
        if (!$first) { $first=$s; $s; continue }
        if ($s.sessionId -cne $first.sessionId -or $s.sceneGeneration -ne $first.sceneGeneration) {
            throw 'Restarted chart crossed a session or scene boundary.'
        }
        if ($s.hostTick -gt $first.hostTick) { $s }
    }
}

function Test-RetryProgress($Samples, [double]$Minimum) {
    $Samples.Count -ge 2 -and $Samples[-1].hostTick -gt $Samples[0].hostTick -and
        $Samples[-1].progressSeconds -gt $Samples[0].progressSeconds -and $Samples[-1].progressSeconds -ge $Minimum
}
