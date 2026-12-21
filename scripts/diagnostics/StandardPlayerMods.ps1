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
