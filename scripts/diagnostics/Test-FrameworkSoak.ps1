#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory,
      [Parameter(Mandatory)][string]$Out,
      [ValidateRange(0,100)][int]$Cycles=20,
      [ValidateRange(10,600)][int]$SteadySeconds=30,
      [ValidateSet('Title','LevelList','Gameplay','SceneCycles','Player')][string]$Scenario='Title',
      [ValidatePattern('^chart\.[a-zA-Z0-9_.-]+\.EZ$')][string]$Chart='chart.PastelLines.RekuMochizuki.0.EZ',
      [ValidatePattern('^chart\.[a-zA-Z0-9_.-]+\.EZ$')][string]$OtherChart='chart.Gleam.Uske.0.EZ')

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')
. (Join-Path $PSScriptRoot 'BasicMenuSample.ps1')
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
$playerMode=$Scenario -eq 'Player'
$mode=if ($playerMode) { 'Standard' } else { 'Developer' }
if ($config.mode -ine $mode -or $config.enableProofPlugins) {throw "Expected a $mode host without proof plugins."}
$basic=@('basic.quick-panel','basic.song-scores','basic.theme')
$original=[IO.File]::ReadAllBytes($activation)
$settings=Get-Content -LiteralPath $activation -Raw | ConvertFrom-Json
$ids=@($settings.data.id | Sort-Object -Unique)
if ($settings.schemaVersion -ne 1 -or $ids.Count -ne $settings.data.Count) {throw 'Invalid activation history.'}
if ($playerMode) {
    Assert-IsolatedSteamClient
    $defaults=@('riz.mod-manager','sample.local-library','tools.local-catalog','sample.play-keys','riz.song-scores')
    $optional=@('riz.background-play','sample.judgement-analysis','riz.practice-tools','basic.theme')
    $allMods=$defaults+$optional
    $receipt=Read-Status "$data/installation.json"
    $dirs=@(Get-ChildItem -LiteralPath "$data/mods" -Directory -Force | ForEach-Object Name)
    if ($receipt.owner -cne 'riz_toolbox' -or $receipt.gameRoot -ine $game -or $receipt.variant -cnotin 'Runtime','LOCAL' -or
        $receipt.fingerprint -cnotmatch '^[0-9a-f]{64}$' -or $config.fullAuditEachTick -or
        (Test-Path -LiteralPath "$game/.riz-toolbox/pending.json") -or (Test-Path -LiteralPath "$game/.riz-toolbox/developer.json") -or
        (Compare-Object $allMods $ids -CaseSensitive) -or (Compare-Object $allMods $dirs -CaseSensitive) -or
        @($settings.data | Where-Object { $_.desiredEnabled -ne ($_.id -cin $defaults) }).Count) {
        throw 'Use a clean Player installation with its default activation choices and no extra mods.'
    }
    if ((Get-FileHash -LiteralPath "$game/GameAssembly.dll").Hash -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {
        throw 'Expected Steam 27110683.'
    }
} elseif (@($basic | Where-Object {$_ -cnotin $ids}).Count) {throw 'Run the installed Basic host once to initialize activation.json.'}
$probes=@('probe.r14.official-control','probe.stock-official-play')
if ($Scenario -notin 'Title','Player') {
    foreach ($id in $probes) {
        if ($id -cnotin $ids -or !(Test-Path -LiteralPath "$data/mods/$id/plugin.json")) {
            throw "Install and discover $id first."
        }
    }
    if ($Scenario -eq 'SceneCycles' -and ($Cycles -lt 2 -or $Chart -ceq $OtherChart)) { throw 'Use two different official EASY charts and at least two cycles.' }
}
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if (Test-Path -LiteralPath $Out) { throw 'Expected a new output directory.' }
$null=New-Item -ItemType Directory -Path $Out
[IO.File]::WriteAllBytes("$Out/activation.before.json",$original)
if (!$playerMode) {
    foreach ($row in $settings.data) { $row.desiredEnabled=$false; $row.explicitlyDisabled=$true }
}
$command=Join-Path $PSScriptRoot '../Send-HostCommand.ps1'
$failures=[Collections.Generic.List[string]]::new()
$child=$null
$testDesktop=$null
function Read-Current {
    $s=Read-Status "$data/status.json"
    for ($attempt=0; !$s -and $attempt -lt 12; $attempt++) {
        Start-Sleep -Milliseconds 50
        $s=Read-Status "$data/status.json"
    }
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
    if ($playerMode -and ($Snapshot.runtime.Mode -cne 'Standard' -or !$Snapshot.runtime.IsValid -or
        $Snapshot.runtime.EnableProofPlugins -or $Snapshot.runtime.FullAuditEachTick -or $Snapshot.developer -or
        $Snapshot.plugins.Count -ne $allMods.Count -or (Compare-Object $allMods @($Snapshot.plugins.Id) -CaseSensitive))) {
        throw 'Standard Player mode or installed plugin inventory changed.'
    }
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
    if ($Scenario -eq 'Gameplay' -and ($before.scene -cne 'Level' -or $before.sceneGeneration -ne $playing.sceneGeneration)) {
        throw 'The original gameplay scene did not survive warmup.'
    }
    if ($Scenario -eq 'LevelList' -and ($before.scene -cne 'LevelList' -or $before.sceneGeneration -ne $menu.sceneGeneration)) {
        throw 'The two measurements must use the original list returned by Back.'
    }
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
    # These totals overlap. Per-phase counters are a breakdown of managed-update.
    foreach ($operation in 'managed-update','adapter-tick','frame-events') {
        $owner=if ($operation -eq 'managed-update') { 'host' } else { 'host-phase' }
        $a=@($before.performance.Callbacks | Where-Object { $_.Owner -ceq $owner -and $_.Operation -ceq $operation })
        $b=@($after.performance.Callbacks | Where-Object { $_.Owner -ceq $owner -and $_.Operation -ceq $operation })
        if ($a.Count -ne 1 -or $b.Count -ne 1 -or $null -eq $a[0].TotalAllocatedBytes -or $null -eq $b[0].TotalAllocatedBytes -or
            $b[0].TotalSamples -le $a[0].TotalSamples -or $b[0].TotalAllocatedBytes -lt $a[0].TotalAllocatedBytes) {
            throw "Missing or reset allocation counters for $operation."
        }
        $r["$($operation)BytesPerCall"]=[Math]::Round(($b[0].TotalAllocatedBytes-$a[0].TotalAllocatedBytes) /
            ($b[0].TotalSamples-$a[0].TotalSamples),2)
    }
    $before | ConvertTo-Json -Depth 50 -Compress | Set-Content -LiteralPath "$Out/$Name-before.json"
    $after | ConvertTo-Json -Depth 50 -Compress | Set-Content -LiteralPath "$Out/$Name-after.json"
    $line=$r|ConvertTo-Json -Compress
    $line | Add-Content -LiteralPath "$Out/measurements.ndjson"
    Write-Output $line
    if ($stalls -ne 0 -or ($Name -ceq 'Empty' -and ($worst95 -gt 1 -or $worst99 -gt 2))) { $failures.Add($Name) }
}
function Set-Group([string[]]$Ids,[bool]$On,[string[]]$Expected,[int]$Index) {
    $verb=if ($On) {'enable'} else {'disable'}
    $results=@(& $command -GameDirectory $game -Action $verb -PluginIds $Ids -WaitSeconds 35 -AwaitActivation:$On)
    if ($LASTEXITCODE -or $results.Count -ne $Ids.Count -or @($results|Where-Object { !$_.Succeeded -or $_.SessionId -cne $session }).Count) {
        throw "Command failed at $Index $verb. $($results | Select-Object PluginId,Outcome,Message | ConvertTo-Json -Compress)"
    }
    Wait-Observation 12 {
        $s=Read-Current
        $s -and @($s.plugins | Where-Object State -eq 2).Count -eq $expected.Count
    } "cycle $Index $verb"
    $s=Read-Current
    Check-State $s $expected
    $resources=@($s.pluginResources | Where-Object { $_.PluginId -cin $Ids } | Sort-Object PluginId)
    [ordered]@{cycle=$Index;action=$verb;revision=$s.revision;resources=$resources;process=$s.processResources} |
        ConvertTo-Json -Depth 8 -Compress | Add-Content -LiteralPath "$Out/cycles.ndjson"
    if (!$On -and @($resources | Where-Object { $_.Scopes -or $_.RetainedOwnedResources -or $_.CachedServiceViews }).Count) {
        throw "Retained resources after disable at $Index"
    }
    if ($resources.Count -ne $Ids.Count) { throw "Incomplete resource counts at $Index" }
}
function Set-Basic([bool]$On,[int]$Index) {
    $expected=@()
    if ($Scenario -eq 'SceneCycles') { $expected+=$probes }
    if ($On) { $expected+=$basic }
    Set-Group $basic $On $expected $Index
}

function Read-BasicMenu([long]$Menu) {
    $status=Read-Current
    Check-State $status ($basic + $probes)
    Get-BasicMenuSample $status $Menu $basic
}

function Wait-BasicMenuUpdate($Before) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        if ($child.HasExited) { throw 'Game exited while waiting for the Basic menu update.' }
        Start-Sleep -Milliseconds 400
        $next=Read-BasicMenu $Before.generation
        if (Test-BasicMenuProgress $Before $next) {return $next}
    } while ($timer.Elapsed.TotalSeconds -lt 20)
    throw "Missing post-activation frames for menu $($Before.generation)."
}

function Start-ObservedChart([string]$Id, [int]$Index) {
    $target="$Out/play-$Index"
    python "$PSScriptRoot/official_play.py" $data $Id --require-controls --wait-ready 55 --timeout 100 1> "$target.json" 2> "$target.log"
    if ($LASTEXITCODE) { throw "Original Play failed for $Id. See $target.log" }
    $receipt=Read-Status "$target.json"
    if (!$receipt.RunId -or $receipt.ChartId -cne $Id -or $receipt.Scene -cne 'Level' -or $receipt.Stage -cne 'started') {
        throw 'Missing chart-specific original Play receipt.'
    }
    Wait-Observation 25 {
        $s=Read-Current
        $s -and $s.sceneGeneration -eq $receipt.SceneGeneration -and $s.developer.RunId -ceq $receipt.RunId -and
            $s.developer.ChartId -ceq $Id -and $s.developer.ControllerObserved -and $s.developer.InformationObserved -and
            $s.developer.Paused -is [bool] -and
            (($s.developer.phase -ceq 'Playing' -and !$s.developer.Paused) -or
             ($s.developer.phase -ceq 'Paused' -and $s.developer.Paused))
    } 'Developer snapshot for the requested original run'
    $receipt
}

function Send-SceneCommand([string]$Action, $Started, [int]$Index) {
    $statusFile="$data/plugin-storage/storage/plugin-probe.r14.official-control/data/runtime-module-proof/control-status.json"
    Wait-Observation 45 {
        $state=(Read-Status $statusFile).state
        $state.observedRunId -ceq $Started.RunId -and
            (($Action -eq 'pause' -and $state.paused) -or
             [bool]($state.operations | Where-Object { $_.action -ieq $Action -and $_.ready -eq $true }))
    } "original $Action readiness"
    $before=Read-Status $statusFile
    if ($before.state.observedRunId -cne $Started.RunId) {throw 'Run changed before command.'}
    $prefix="$Out/$Index-$Action"
    # Losing focus may already have paused this exact run. Do not double-pause
    # or count a state observation as an accepted command.
    if ($Action -eq 'pause' -and $before.state.paused) {
        $before | ConvertTo-Json -Depth 12 -Compress | Set-Content -LiteralPath "$prefix-observed.json"
        return
    }
    $send=@{GameDirectory=$game; ProbeId=$probes[0]; ExpectedRunId=$Started.RunId; ExpectedProbeSessionId=$before.sessionId
        ExpectedGeneration=$before.state.controllerGeneration; Action=$Action; WaitSeconds=45
        BeforeStatusPath="$prefix-before.json"; RequestPath="$prefix-request.json"; ReceiptPath="$prefix-receipt.json"}
    & "$PSScriptRoot/../Send-ProbeControl.ps1" @send *> "$prefix.log"
    $answer=Read-Status "$prefix-receipt.json"
    if (!$answer.result.success -or $answer.action -ine $Action) {throw "No successful $Action receipt for $Index"}
}

function Return-ToLevelList($Started,$First,[int]$Index) {
    if (!$First -or $First.developer.RunId -cne $Started.RunId) { throw 'Missed the current original run.' }
    Send-SceneCommand 'pause' $Started $Index
    Send-SceneCommand 'back' $Started $Index
    Wait-Observation 45 {
        $s=Read-Current
        $s -and $s.scene -ceq 'LevelList' -and $s.sceneGeneration -gt $Started.SceneGeneration -and
            !$s.developer.ControllerObserved -and !$s.developer.InformationObserved -and !$s.developer.RunId -and
            @($s.developer.changes | Where-Object { $_.kind -ceq 'RunEnded' -and $_.Revision -gt $First.developer.Revision }).Count -ge 1
    } 'return to the original list and retire the observed run'
    Read-Current
}

function Test-SceneCycles {
    $runs=[Collections.Generic.HashSet[string]]::new()
    $lastScene=0
    $owned=$null
    Set-Basic $true 0
    for ($i=1; $i -le $Cycles; $i++) {
        # A control activation accepts at most 32 commands. If focus stays
        # with the game each round needs both Pause and Back. Renew only at
        # the list boundary, leaving the original Play observer active.
        if ($i -gt 1) {
            $mailbox="$data/plugin-storage/storage/plugin-probe.r14.official-control/data/runtime-module-proof/control-status.json"
            $active=Read-Status $mailbox
            if (!$active -or !$active.active -or ($active.maxCommands - $active.commandsConsumed) -lt 2) {
                if ((Read-Current).scene -cne 'LevelList') { throw 'Unsafe control renewal outside the list.' }
                Set-Group @($probes[0]) $false ($basic + $probes[1]) $i
                Set-Group @($probes[0]) $true ($basic + $probes) $i
                Wait-Observation 15 {
                    $next=Read-Status $mailbox
                    $next.active -and $next.sessionId -and $next.sessionId -cne $active.sessionId -and
                        $next.commandsConsumed -eq 0 -and $next.maxCommands -ge 2
                } 'fresh control activation'
            }
        }
        $id=if ($i % 2) { $Chart } else { $OtherChart }
        $started=Start-ObservedChart $id $i
        if (!$runs.Add($started.RunId) -or $started.SceneGeneration -le $lastScene) {throw 'Run or scene was reused.'}
        $first=Read-Current
        if ($i -eq 1) { $first | ConvertTo-Json -Depth 50 -Compress | Set-Content "$Out/playing.json" }
        $starts=@($first.developer.changes | Where-Object { $_.kind -ceq 'RunStarted' -and $_.SceneGeneration -eq $started.SceneGeneration })
        if ($starts.Count -ne 1) { throw 'Missing or duplicate start for this level generation.' }
        $back=Return-ToLevelList $started $first $i
        $lastScene=$back.sceneGeneration
        $events=@($back.developer.changes | Where-Object { $_.Revision -ge $starts[0].Revision })
        if (!$events.Count -or $events[0].Revision -ne $starts[0].Revision -or
            $events[-1].Revision -ne $back.developer.Revision -or
            $events.Count -ne ($back.developer.Revision - $starts[0].Revision + 1) -or
            @($events | Where-Object kind -ceq 'RunStarted').Count -ne 1) {
            throw "Incomplete or duplicate start history at round $i"
        }
        $ends=@($events | Where-Object kind -ceq 'RunEnded')
        if ($ends.Count -ne 1 -or $ends[0].endReason -cne 'Aborted' -or $ends[0].source -cne 'VerifiedCallback' -or
            @($events | Where-Object kind -ceq 'Paused').Count -ne 1) {throw "Duplicate or missing transition in round $i"}
        Set-Basic $false $i
        Set-Basic $true $i
        $activationSample=Read-BasicMenu $lastScene
        $firstUpdate=Wait-BasicMenuUpdate $activationSample
        $restored=Wait-BasicMenuUpdate $firstUpdate
        [ordered]@{round=$i;activated=$activationSample;first=$firstUpdate;second=$restored} |
            ConvertTo-Json -Depth 8 -Compress | Add-Content -LiteralPath "$Out/menu-samples.ndjson"
        Assert-BasicMenuOwnership $firstUpdate $restored $owned
        $counts=$restored.owned
        if (!$owned) { $owned=$counts }
        [ordered]@{round=$i;chart=$id;run=$started.RunId;level=$started.SceneGeneration;menu=$lastScene;
            pauseRequested=(Test-Path -LiteralPath "$Out/$i-pause-receipt.json");changes=$events;owned=$counts;process=$restored.process} | ConvertTo-Json -Depth 8 -Compress |
            Add-Content -LiteralPath "$Out/scenes.ndjson"
        Write-Output "PASS $i of $Cycles  $id  run $($started.RunId)  scene $lastScene  resources $counts"
    }
}

$previousId=(Read-Status "$data/status.json").diagnostics.SessionId
try {
    if (!$playerMode) { $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $activation -Encoding utf8 }
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $arguments=@('-logFile',('"' + "$Out/player.log" + '"'))
    if ($Scenario -eq 'Gameplay') {
        $arguments+="--riztoolbox-pause-first-ready=$Chart"
        $arguments+='--riztoolbox-probe-continuous-clock'
    }
    if ($playerMode) {
        $testDesktop=[RizControlProbeWindow]::new()
        $child=$testDesktop.StartPlayerTest($game,"$Out/player.log")
    } else {
        $child=Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru -ArgumentList $arguments
    }
    $child.Id | Set-Content -LiteralPath "$Out/pid.txt"
    Wait-Observation 110 {
        $s=Read-Status "$data/status.json"
        $s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and $s.diagnostics.SessionId -and
            $s.diagnostics.SessionId -cne $previousId -and $s.sceneObservation -eq 'Observed' -and $s.lastCompletedHostTickSequence -gt 150
    } 'live host session'
    $session=(Read-Status "$data/status.json").diagnostics.SessionId
    $s=Read-Current
    if ($s.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {throw 'Wrong game build.'}
    if ($playerMode) {
        # Measure what the installer actually enabled before sending any commands.
        Measure-Phase PlayerDefault $defaults
        Set-Group $defaults $false @() 0
        Measure-Phase Empty @()
        Set-Group $allMods $true $allMods 0
        Measure-Phase PlayerAll $allMods
        for ($i=1; $i -le $Cycles; $i++) {
            foreach ($id in $allMods) {
                $others=@($allMods | Where-Object { $_ -cne $id })
                Set-Group @($id) $false $others $i
                Set-Group @($id) $true $allMods $i
            }
            Write-Output "Player individual mod cycles: $i of $Cycles"
        }
        Set-Group $optional $false $defaults ($Cycles+1)
        if ($failures.Count) {throw "Steady-state threshold exceeded: $failures"}
        return
    } elseif ($Scenario -eq 'LevelList') {
        Set-Group $probes $true $probes 0
        $started=Start-ObservedChart $Chart 1
        $menu=Return-ToLevelList $started (Read-Current) 1
        if (!$menu -or $menu.scene -cne 'LevelList') { throw 'Original level list not observed.' }
        $menu | ConvertTo-Json -Depth 50 -Compress | Set-Content "$Out/returned.json"
        Set-Group $probes $false @() 0
    } elseif ($Scenario -ne 'Title') {
        Set-Group $probes $true $probes 0
        if ($Scenario -eq 'SceneCycles') {
            Test-SceneCycles
            return
        }
        $started=Start-ObservedChart $Chart 1
        # Exercise the same original Retry route as Test-OfficialRetry. A
        # successful native call alone cannot establish that the clock restarted.
        $controlFile="$data/plugin-storage/storage/plugin-probe.r14.official-control/data/runtime-module-proof/control-status.json"
        Send-SceneCommand 'retry' $started 1
        $retry=Read-Status "$Out/1-retry-receipt.json"
        Wait-Observation 65 {
            $current=Read-Status $controlFile
            $state=$current.state
            $s=Read-Current
            $current.sessionId -ceq $retry.sessionId -and $state.observedRunId -and
                $state.observedRunId -cne $started.RunId -and $state.timeReady -and $state.playing -and !$state.paused -and
                $s.developer.RunId -ceq $state.observedRunId -and $s.developer.ChartId -ceq $Chart -and
                $s.developer.phase -ceq 'Playing' -and $s.developer.Paused -eq $false -and
                $s.developer.ControllerObserved -and $s.developer.InformationObserved
        } 'observed original retry on the same chart'
        . (Join-Path $PSScriptRoot 'RetryPlayback.ps1')
        $restart=Read-Status $controlFile
        $next=$restart.state.observedRunId
        if (!$next -or $next -ceq $started.RunId -or $restart.sessionId -cne $retry.sessionId) {
            throw 'Retry identity changed before countdown.'
        }
        $clock=@{}
        Wait-Observation 25 {
            $log=@(Get-Content -LiteralPath "$data/toolbox.log" -Tail 1000 -ErrorAction SilentlyContinue)
            $clock.samples=@(Get-RetrySamples $log $next $Chart $restart.state.controllerGeneration $child.StartTime)
            Test-RetryProgress $clock.samples 2
        } 'positive, advancing time after the retry countdown'
        $clock.samples | ConvertTo-Json -Depth 6 | Set-Content "$Out/retry-samples.json"
        $playing=Read-Current
        if ($playing.developer.RunId -cne $next -or $playing.developer.RunId -ceq $started.RunId -or
            $playing.developer.ChartId -cne $Chart -or $playing.developer.phase -cne 'Playing') {
            throw 'Retry observation changed before withdrawal.'
        }
        $playing | ConvertTo-Json -Depth 50 -Compress | Set-Content "$Out/playing.json"
        Set-Group $probes $false @() 0
    }
    Measure-Phase Empty @()
    Set-Basic $true 0
    Measure-Phase Basic $basic
    if ($Scenario -eq 'Gameplay') {
        # Re-establish independent observation after both measurement windows.
        Set-Group $probes $true ($basic + $probes) 0
        Wait-Observation 15 {
            $s=Read-Current
            $s -and $s.scene -ceq 'Level' -and $s.sceneGeneration -eq $playing.sceneGeneration -and
                $s.developer.phase -ceq 'Playing' -and $s.developer.ChartId -ceq $Chart -and $s.developer.Paused -eq $false -and
                $s.developer.ControllerObserved -and $s.developer.InformationObserved
        } 'original chart still playing after measurements'
        $resumed=Read-Current
        $recent=@($resumed.developer.changes | Where-Object { $_.Revision -gt $playing.developer.Revision })
        if (!$resumed.developer.RunId -or $resumed.developer.RunId -ceq $playing.developer.RunId -or
            $resumed.sceneGeneration -ne $playing.sceneGeneration -or $resumed.developer.ChartId -cne $Chart -or
            $resumed.developer.phase -cne 'Playing' -or $resumed.developer.Paused -ne $false -or
            !$recent.Count -or $recent[0].Revision -ne ($playing.developer.Revision + 1) -or
            $recent[-1].Revision -ne $resumed.developer.Revision -or
            @($recent | Where-Object kind -in 'RunStarted','RunEnded','SceneChanged','Paused').Count) {
            throw 'Observer reacquisition lost history, reused a token or replayed a lifecycle transition.'
        }
        $resumed | ConvertTo-Json -Depth 50 -Compress | Set-Content "$Out/reacquired.json"
        Write-Output 'PASS same chart observed without duplicate start, exit or stale control token'
        if ($failures.Count) {throw "Steady-state threshold exceeded: $failures"}
        return
    }
    for ($i=1; $i -le $Cycles; $i++) {
        Set-Basic $false $i
        Set-Basic $true $i
        if (!($i % 5)) { Write-Output "Basic disable / enable: $i of $Cycles" }
    }
    if ($failures.Count) {throw "Steady-state threshold exceeded: $failures"}
} finally {
    if ($child) {
        Copy-Item -LiteralPath "$data/status.json" -Destination "$Out/last.json" -ErrorAction SilentlyContinue
        try { Close-IsolatedGame $child $game $Out -TestDesktop $testDesktop }
        finally { if ($testDesktop) { $testDesktop.Dispose() } }
    } elseif ($testDesktop) {
        $testDesktop.Dispose()
    }
    if (!$child -or $child.HasExited) {
        [IO.File]::WriteAllBytes($activation,$original)
        if ((Get-FileHash -LiteralPath $activation).Hash -ne (Get-FileHash -LiteralPath "$Out/activation.before.json").Hash) {
            throw 'Failed to restore activation settings.'
        }
    }
    if ($playerMode -and $child -and $child.HasExited -and $child.ExitCode -ne 0) { throw "Player exited with $($child.ExitCode)." }
}
