#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory,
      [Parameter(Mandatory)][string]$Out,
      [ValidateRange(0,100)][int]$Cycles=20,
      [ValidateRange(10,600)][int]$SteadySeconds=30)

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')
$game=(Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
    throw 'Use an idle, isolated test copy outside Steam.'
}
$data=Join-Path $game 'BepInEx/RizToolbox'
$activation=Join-Path $data 'activation.json'
foreach ($p in @("$game/Rizline.exe",$activation)) {
    while ($p) {
        if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path refused: $p" }
        $p=Split-Path -Parent $p
    }
}
$config=Get-Content -LiteralPath "$data/runtime.json" -Raw | ConvertFrom-Json
if ($config.mode -ine 'Developer' -or $config.enableProofPlugins) {throw 'Expected a Developer host without proof plugins.'}
$basic=@('basic.quick-panel','basic.song-scores','basic.theme')
$original=[IO.File]::ReadAllBytes($activation)
$settings=Get-Content -LiteralPath $activation -Raw | ConvertFrom-Json
$ids=@($settings.data.id | Sort-Object -Unique)
if ($settings.schemaVersion -ne 1 -or $ids.Count -ne $settings.data.Count -or
    @($basic | Where-Object {$_ -cnotin $ids}).Count) { throw 'Run the installed Basic host once to initialize activation.json.' }
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if (Test-Path -LiteralPath $Out) { throw 'Expected a new output directory.' }
$null=New-Item -ItemType Directory -Path $Out
[IO.File]::WriteAllBytes("$Out/activation.before.json",$original)
foreach ($row in $settings.data) { $row.desiredEnabled=$false; $row.explicitlyDisabled=$true }
$command=Join-Path $PSScriptRoot '../Send-HostCommand.ps1'
$failures=[Collections.Generic.List[string]]::new()
$child=$null
function Read-Current {
    $s=Read-Status "$data/status.json"
    if ($s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and
        $s.diagnostics.SessionId -ceq $session -and $s.statusCapture.TruncatedValues -eq 0) { $s }
}
function Find-Series($Snapshot) {
    $rows=@($Snapshot.performance.Callbacks | Where-Object { $_.Owner -ceq 'runtime' -and $_.Operation -ceq 'after-entry-total' })
    if ($rows.Count -ne 1 -or $null -eq $rows[0].SamplesAtLeast50Milliseconds -or
        $Snapshot.performance.DroppedSeriesSamples -ne 0) { throw 'Current, complete SDK 1.8 runtime counters required.' }
    $rows[0]
}
function Check-State($Snapshot, [string[]]$Expected) {
    $enabled=@($Snapshot.plugins | Where-Object State -eq 2 | ForEach-Object Id)
    $bad=@($Snapshot.plugins | Where-Object { $_.State -notin 0,2 -or $_.DesiredEnabled -ne ($_.State -eq 2) -or $_.LastError })
    if (!$Snapshot -or $bad.Count -or $enabled.Count -ne $Expected.Count -or @($enabled | Where-Object {$_ -cnotin $Expected}).Count) {
        throw "Unexpected activation state: $($Snapshot.plugins | ConvertTo-Json -Compress -Depth 4)"
    }
}
function Measure-Phase([string]$Name,[string[]]$Expected) {
    Start-Sleep -Seconds 8
    $before=Read-Current
    Check-State $before $Expected
    $first=Find-Series $before
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $worst95=$worst99=$worstMax=0.0
    $rev=$before.revision
    $windows=0
    while ($true) {
        Start-Sleep -Milliseconds 650
        if ($child.HasExited) {throw "Game exited during $Name"}
        if ($timer.Elapsed.TotalSeconds -gt ($SteadySeconds + 100)) {throw "No complete steady-state window in $Name"}
        $after=Read-Current
        if (!$after -or $after.revision -le $rev) {continue}
        $rev=$after.revision
        Check-State $after $Expected
        if ($after.sceneGeneration -ne $before.sceneGeneration -or $after.performance.SessionId -cne $before.performance.SessionId) {throw 'Scene or collector changed during measurement.'}
        $last=Find-Series $after
        if ($last.TotalSamples - $first.TotalSamples -lt $after.performance.RetainedSamplesPerSeries) { continue }
        if ($last.WindowSamples -ne $after.performance.RetainedSamplesPerSeries) { throw 'Incomplete performance window.' }
        $windows++
        $worst95=[Math]::Max($worst95,$last.P95Milliseconds)
        $worst99=[Math]::Max($worst99,$last.P99Milliseconds)
        $worstMax=[Math]::Max($worstMax,$last.WindowMaximumMilliseconds)
        # A duplicate or unreadable revision must never end an interval.
        $duration=([DateTimeOffset]$after.performance.CapturedAtUtc - [DateTimeOffset]$before.performance.CapturedAtUtc).TotalSeconds
        if ($duration -ge $SteadySeconds) { break }
    }
    $stalls=$last.SamplesAtLeast50Milliseconds - $first.SamplesAtLeast50Milliseconds
    $r=[ordered]@{phase=$Name;scene=$after.scene;seconds=$duration
        session=$after.performance.SessionId; windows=$windows; samples=$last.TotalSamples-$first.TotalSamples
        worstWindowP95=$worst95;worstWindowP99=$worst99;worstWindowPeak=$worstMax;intervalAtLeast50ms=$stalls}
    $before | ConvertTo-Json -Depth 50 -Compress | Set-Content -LiteralPath "$Out/$Name-before.json"
    $after | ConvertTo-Json -Depth 50 -Compress | Set-Content -LiteralPath "$Out/$Name-after.json"
    $line=$r|ConvertTo-Json -Compress
    $line | Add-Content -LiteralPath "$Out/measurements.ndjson"
    Write-Output $line
    if ($stalls -ne 0 -or ($Name -ceq 'Empty' -and ($worst95 -gt 1 -or $worst99 -gt 2))) { $failures.Add($Name) }
}
function Set-Basic([bool]$On,[int]$Index) {
    $verb=if ($On) {'enable'} else {'disable'}
    $results=@(& $command -GameDirectory $game -Action $verb -PluginIds $basic -WaitSeconds 35 -AwaitActivation:$On)
    if ($LASTEXITCODE -or $results.Count -ne $basic.Count -or @($results|Where-Object { !$_.Succeeded -or $_.SessionId -cne $session }).Count) {
        throw "Command failed at $Index $verb. $($results | Select-Object PluginId,Outcome,Message | ConvertTo-Json -Compress)"
    }
    $expected=if ($On) {,$basic} else {,@()}
    Wait-Observation 12 {
        $s=Read-Current
        $s -and @($s.plugins | Where-Object State -eq 2).Count -eq $expected.Count
    } "cycle $Index $verb"
    $s=Read-Current
    Check-State $s $expected
    $resources=@($s.pluginResources | Where-Object { $_.PluginId -cin $basic } | Sort-Object PluginId)
    [ordered]@{cycle=$Index;action=$verb;revision=$s.revision;resources=$resources;process=$s.processResources} |
        ConvertTo-Json -Depth 8 -Compress | Add-Content -LiteralPath "$Out/cycles.ndjson"
    if (!$On -and @($resources | Where-Object { $_.Scopes -or $_.RetainedOwnedResources -or $_.CachedServiceViews }).Count) {
        throw "Retained resources after disable at $Index"
    }
    if ($resources.Count -ne $basic.Count) { throw "Incomplete resource counts at $Index" }
}
$previousId=(Read-Status "$data/status.json").diagnostics.SessionId
try {
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $activation -Encoding utf8
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $child=Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru -ArgumentList @('-logFile',('"' + "$Out/player.log" + '"'))
    $child.Id | Set-Content -LiteralPath "$Out/pid.txt"
    Wait-Observation 110 {
        $s=Read-Status "$data/status.json"
        $s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and $s.diagnostics.SessionId -and
            $s.diagnostics.SessionId -cne $previousId -and $s.sceneObservation -eq 'Observed' -and $s.lastCompletedHostTickSequence -gt 150
    } 'live host session'
    $session=(Read-Status "$data/status.json").diagnostics.SessionId
    $s=Read-Current
    if ($s.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {throw 'Wrong game build.'}
    Measure-Phase Empty @()
    Set-Basic $true 0
    Measure-Phase Basic $basic
    for ($i=1; $i -le $Cycles; $i++) {
        Set-Basic $false $i
        Set-Basic $true $i
        if (!($i % 5)) { Write-Output "Basic disable / enable: $i of $Cycles" }
    }
    if ($failures.Count) {throw "Steady-state threshold exceeded: $failures"}
} finally {
    if ($child) { Close-IsolatedGame $child $game $Out }
    if (!$child -or $child.HasExited) {
        [IO.File]::WriteAllBytes($activation,$original)
        if ((Get-FileHash -LiteralPath $activation).Hash -ne (Get-FileHash -LiteralPath "$Out/activation.before.json").Hash) {
            throw 'Failed to restore activation settings.'
        }
    }
}
