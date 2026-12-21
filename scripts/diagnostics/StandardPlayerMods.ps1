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
    } | ConvertTo-Json -Depth 4 -Compress | Add-Content -LiteralPath "$OutputRoot/player-mods.ndjson"
}

function Confirm-PlayerReports($Events,[string[]]$RunIds) {
    if ($RunIds.Count -ne 2 -or $RunIds[0] -ceq $RunIds[1] -or
        @($RunIds | Where-Object { $_ -cnotmatch '^[0-9a-f]{32}$' }).Count) {
        throw 'Expected two distinct LOCAL runs.'
    }
    $armed=@($Events | Where-Object { $_.Owner -ceq 'riz.background-play' -and
        $_.Message.StartsWith('[riz.background-play] Background play armed ', [StringComparison]::Ordinal) })
    $prefix='[sample.judgement-analysis] Judgement analysis '
    $reports=@($Events | Where-Object { $_.Owner -ceq 'sample.judgement-analysis' -and
        $_.Message.StartsWith($prefix, [StringComparison]::Ordinal) })
    if ($armed.Count -ne 1 -or $reports.Count -ne $RunIds.Count) {
        throw 'Expected one background-play activation and one judgement report per run. Check the distribution log setting.'
    }
    for ($i=0; $i -lt $RunIds.Count; $i++) {
        if (!$reports[$i].Message.StartsWith("$prefix$($RunIds[$i]): ", [StringComparison]::Ordinal) -or
            $reports[$i].Sequence -le $armed[0].Sequence) {
            throw 'Judgement report came from a different run or preceded background-play activation.'
        }
    }
    # Preserve unknown timing as logged. A missed note has no measured offset.
    @($armed[0].Line) + @($reports.Line)
}
