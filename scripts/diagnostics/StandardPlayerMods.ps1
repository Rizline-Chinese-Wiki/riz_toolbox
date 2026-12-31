# Only enable a known Player set in an isolated installation. The fixture
# has no authority to turn on unrelated third-party mods or a developer panel.
function Get-VerifiedLocalPlayer([string]$Root,[string]$Creator,[string]$Archive) {
    $base=Join-Path $Root 'BepInEx/RizToolbox'
    $config=Read-Status "$base/runtime.json"
    if ($config.mode -cne 'Standard' -or $config.fullAuditEachTick -or $config.enableProofPlugins -or
        (Test-Path -LiteralPath "$Root/.riz-toolbox/observers-be789.json")) {
        throw 'Use an isolated Standard LOCAL Player without additional observers.'
    }
    $ids=@('basic.theme','riz.background-play','riz.mod-manager','riz.practice-tools','riz.song-scores',
        'sample.judgement-analysis','sample.local-library','sample.play-keys','tools.local-catalog')
    $dirs=@(Get-ChildItem -LiteralPath "$base/mods" -Directory -Force)
    if (($dirs | Where-Object LinkType) -or (Compare-Object $ids $dirs.Name -CaseSensitive)) {
        throw 'Use the nine unmodified Player mods without external packages.'
    }
    $null=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath "$Creator/tools/creator/RizToolbox.Installation.dll").Path)
    $bundle=[RizToolbox.Installation.PlayerBundle]::new([IO.File]::OpenRead((Resolve-Path -LiteralPath $Archive).Path))
    try {
        $bundle.Verify()
        $installer=[RizToolbox.Installation.PlayerInstaller]::new($bundle)
        $state=$installer.InspectForMaintenance($Root)
        if (!$state.Supported -or !$state.Installed -or $state.Running -or $state.NeedsRecovery -or $state.ActivationError -or
            $state.RepairFiles.Count -or $state.MaintenanceBlock -or $state.Fingerprint -ine $bundle.Fingerprint -or
            $bundle.Manifest.Variant -cne 'LOCAL' -or (Compare-Object $ids $bundle.Manifest.Mods.Id -CaseSensitive)) {
            throw 'The LOCAL Player ZIP and installation must match.'
        }
        [pscustomobject]@{mods=$ids;fingerprint=$bundle.Fingerprint;runtime=(Get-FileHash "$base/runtime.json").Hash}
    } finally { $bundle.Dispose() }
}

function Save-PlayerModObservation($Player,$Snapshot,[string]$Session,[int]$ProcessId,[string]$Stage,[string]$OutputRoot) {
    $expected=@($Player.mods)+@('fixture.local-catalog')
    if ($Snapshot.stopped -or $Snapshot.diagnostics.SessionId -cne $Session -or $Snapshot.processResources.processId -ne $ProcessId -or
        $Snapshot.runtime.Mode -cne 'Standard' -or !$Snapshot.runtime.IsValid -or $Snapshot.runtime.EnableProofPlugins -or
        $Snapshot.developer -or (Compare-Object $expected $Snapshot.plugins.Id -CaseSensitive)) {
        throw "Unexpected session or plugin list at $Stage."
    }
    $bad=@($Snapshot.plugins | Where-Object { $_.State -ne 2 -or !$_.DesiredEnabled -or $_.LastError -or $_.Failure })
    if ($bad.Count) { throw "Inactive or failed mods at $Stage. $($bad.Id -join ', ')" }
    [ordered]@{
        stage=$Stage; session=$Session; processId=$ProcessId; fingerprint=$Player.fingerprint
        scene=$Snapshot.scene; generation=$Snapshot.sceneGeneration; tick=$Snapshot.lastCompletedHostTickSequence
        mode=$Snapshot.runtime.Mode; active=@($Snapshot.plugins.Id | Sort-Object)
        process=$Snapshot.processResources; resources=$Snapshot.pluginResources
    } | ConvertTo-Json -Depth 4 -Compress | Add-Content -LiteralPath "$OutputRoot/player-mods.ndjson"
}

function Confirm-PlayerReports($Events,[string[]]$RunIds,[string]$InterruptedRun = '',
                               [ValidateRange(2,40)][int]$ExpectedRuns = 2) {
    if ($RunIds.Count -ne $ExpectedRuns -or ($InterruptedRun -and $ExpectedRuns -ne 2) -or
        @($RunIds | Sort-Object -Unique).Count -ne $ExpectedRuns -or
        @($RunIds | Where-Object { $_ -cnotmatch '^[0-9a-f]{32}$' }).Count) {
        throw "Expected $ExpectedRuns distinct LOCAL runs."
    }
    $armed=@($Events | Where-Object { $_.Owner -ceq 'riz.background-play' -and
        $_.Message.StartsWith('[riz.background-play] Background play armed ', [StringComparison]::Ordinal) })
    $prefix='[sample.judgement-analysis] Judgement analysis '
    $reports=@($Events | Where-Object { $_.Owner -ceq 'sample.judgement-analysis' -and
        $_.Message.StartsWith($prefix, [StringComparison]::Ordinal) })
    # JudgementAnalysis emits an interrupted run only if it already observed
    # notes. It must never replace a completed run or arrive out of order.
    if ($InterruptedRun) {
        if ($InterruptedRun -cnotmatch '^[0-9a-f]{32}$' -or $InterruptedRun -cin $RunIds) {
            throw 'Expected a distinct interrupted LOCAL run.'
        }
        if ($reports.Count -eq 3) { $RunIds=@($RunIds[0],$InterruptedRun,$RunIds[1]) }
    }
    if ($armed.Count -ne 1 -or $reports.Count -ne $RunIds.Count) {
        throw 'Expected one background-play activation and one judgement report per run. Check the distribution log setting.'
    }
    for ($i=0; $i -lt $RunIds.Count; $i++) {
        $header="$prefix$($RunIds[$i]): "
        if (!$reports[$i].Message.StartsWith($header, [StringComparison]::Ordinal) -or
            $reports[$i].Sequence -le $armed[0].Sequence) {
            throw 'Judgement report came from a different run or preceded background-play activation.'
        }
        $summary=& "$PSScriptRoot/Measure-Judgement.ps1" -Summary $reports[$i].Message.Substring($header.Length)
        # This Player's Steam 27110683 judgement source publishes RawGameUnits only.
        if ($summary.timed -ne 0) {throw 'Steam 27110683 cannot supply calibrated millisecond judgements.'}
    }
    # Preserve unknown timing as logged. A missed note has no measured offset.
    @($armed[0].Line) + @($reports.Line)
}

# Confirm two different pieces of evidence for each Tide Signal attempt.
# The Practice mod reads its own command receipt and supplies the label. A
# separate observer checks the controller's actual modifications before resume.
function Confirm-PracticeReports($Events,[string[]]$RunIds,[string]$Tag,[object[]]$Lifecycle) {
    if ($RunIds.Count -ne 2 -or $RunIds[0] -ceq $RunIds[1] -or $Tag -cnotmatch '^[0-9a-f]{32}$' -or
        @($RunIds | Where-Object { $_ -cnotmatch '^[0-9a-f]{32}$' }).Count) {
        throw 'Practice requires two distinct runs and a test tag.'
    }
    if ($Events.Message -match 'Original gameplay HUD (unavailable|cleanup failed)|HUD section (riz\.practice-tools|fixture\.local-catalog)/') {
        throw 'Practice stock HUD reported an error.'
    }
    if ($Lifecycle.Count -ne 6) { throw 'Practice requires exactly one pause and one resume per attempt.' }
    $mod='riz.practice-tools'
    $probe='fixture.local-catalog'
    $all=@($Events | Where-Object { $_.Owner -cin $mod,$probe })
    $samples=@($all | Where-Object { $_.Owner -ceq $probe -and $_.Message.Contains(' practice sample ') })
    $rows=@($all | Where-Object { !$_.Message.Contains(' practice sample ') })
    if ($rows.Count -ne 8 -or $samples.Count -ne 6 -or $all.Count -ne 14) { throw 'Practice evidence missing or duplicated.' }
    $previous=0
    foreach ($item in $all) {
        if ($item.Sequence -le $previous) { throw 'Practice events out of order.' }
        $previous=$item.Sequence
    }
    foreach ($i in 0,1) {
        $id=$RunIds[$i]
        $group=$rows[($i*4)..($i*4+3)]
        # These markers come from the host, independently of both plugins.
        # Focus flags by themselves do not establish who paused the game.
        $cycle=$Lifecycle[($i*3)..($i*3+2)]
        if (($cycle.kind -join ',') -cne 'RunStarted,Paused,Resumed' -or
            @($cycle | Where-Object runId -cne $id).Count -or
            $cycle[0].revision -ge $cycle[1].revision -or $cycle[1].revision -ge $cycle[2].revision -or
            $cycle[0].sequence -ge $group[0].Sequence -or $cycle[0].sequence -ge $cycle[1].sequence -or
            $cycle[2].sequence -le $group[3].Sequence -or
            ($i -gt 0 -and $cycle[0].sequence -le $Lifecycle[2].sequence)) {
            throw 'Practice did not observe a complete pause and resume on each run.'
        }
        $revision=$cycle[1].revision
        $hud=$samples[($i*3)..($i*3+2)]
        if ($hud[0].Message -cne "[$probe] $Tag practice sample $id playing" -or
            $hud[1].Message -cne "[$probe] $Tag practice sample $id paused" -or
            $hud[2].Message -cne "[$probe] $Tag practice sample $id resumed" -or
            $hud[0].Sequence -le $cycle[0].sequence -or $hud[0].Sequence -ge $cycle[1].sequence -or
            $hud[1].Sequence -le $cycle[1].sequence -or $hud[1].Sequence -ge $group[3].Sequence -or
            $hud[2].Sequence -le $cycle[2].sequence -or ($i -eq 0 -and $hud[2].Sequence -ge $Lifecycle[3].sequence)) {
            throw 'Practice did not share the original pause menu or restore the other SDK display.'
        }
        $receipts=@($group | Where-Object Owner -ceq $mod)
        $observations=@($group | Where-Object Owner -ceq $probe)
        if ($receipts.Count -ne 2 -or $observations.Count -ne 2 -or $group[3].Owner -cne $probe -or
            $receipts[1].Sequence -le $cycle[1].sequence -or $observations[0].Sequence -le $cycle[1].sequence -or
            $receipts[0].Message -cne "[$mod] Practice pause confirmed $id Miss 1" -or
            $observations[1].Message -cne "[$probe] $Tag resume requested $id 1" -or
            $observations[0].Message -cne "[$probe] $Tag practice owner $id $revision" -or
            $receipts[1].Message -cne "[$mod] Practice pause text $id $revision") {
            throw 'Practice receipt, stock text, lifecycle revision or resume does not match.'
        }
    }
    $all.Line
}
