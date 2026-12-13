#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory, [Parameter(Mandatory)][string]$Out,
      [ValidatePattern('^chart\.[a-zA-Z0-9_.-]+\.EZ$')][string]$Chart='chart.PastelLines.RekuMochizuki.0.EZ',
      [ValidateSet('None','Back','Skip','Resume','Result')][string]$FinishAction='None',
      [switch]$WithSamples)
$Repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Item -LiteralPath $game).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Use an isolated game copy for the playback probe.'
}
if (Test-Path -LiteralPath $Out) { throw 'Expected a fresh output directory.' }
$Out=[IO.Path]::GetFullPath($Out)
$data = Join-Path $game 'BepInEx/RizToolbox'
$config=Get-Content -Raw -LiteralPath "$data/runtime.json" | ConvertFrom-Json
if ($config.mode -ine 'Developer') {throw 'Expected a Developer test host.'}
foreach ($id in 'probe.r14.official-control','probe.stock-official-play') {
    if (!(Test-Path -LiteralPath "$data/mods/$id/plugin.json")) { throw "Missing test plugin $id" }
}
$commandProbe = 'probe.r14.official-control'
if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) { throw 'Another game session is open.' }
New-Item -ItemType Directory -Path $Out | Out-Null
$env:SteamAppId = '2272590'
$env:SteamGameId = '2272590'
$toolboxLog = Join-Path $data 'toolbox.log'
$launchLabel = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffffff')
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class RizControlProbeWindow
{
    private delegate bool VisitWindow(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(VisitWindow visit, IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);

    public static bool RequestClose(uint pid)
    {
        bool sent = false;
        EnumWindows((window, context) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != pid) return true;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() != "UnityWndClass") return true;
            sent = PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            return false;
        }, IntPtr.Zero);
        return sent;
    }
}
'@
$arguments = @('-logFile', ('"' + (Join-Path $Out 'player.log') + '"'), "--riztoolbox-pause-first-ready=$chart", "--riztoolbox-probe-continuous-clock")
$child = Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -ArgumentList $arguments -WindowStyle Hidden -PassThru
$child.Id | Set-Content -LiteralPath "$Out/pid.txt"
function Read-Status($path) {
    if (Test-Path -LiteralPath $path) {
        try { Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -ErrorAction Stop } catch {}
    }
}
function Wait-Observation([int]$seconds, [scriptblock]$predicate, [string]$label) {
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($child.HasExited) { throw "Isolated game exited with code $($child.ExitCode) before $label." }
        if (& $predicate) { return }
        Start-Sleep -Seconds 1
    } while ($elapsed.Elapsed.TotalSeconds -lt $seconds)
    throw "No current observation for $label after $seconds seconds."
}
function Read-RunLog([switch]$IncludeHistory) {
    $sources = if ($IncludeHistory) { @("$toolboxLog.3", "$toolboxLog.2", "$toolboxLog.1", $toolboxLog) } else { @($toolboxLog) }
    foreach ($source in $sources) {
        if (!(Test-Path -LiteralPath $source)) { continue }
        $read = @{ LiteralPath = $source; ErrorAction = 'SilentlyContinue' }
        if (!$IncludeHistory) { $read.Tail = 1000 }
        Get-Content @read | Where-Object {
            $_.Length -ge 27 -and $_ -match '^\d{4}-\d{2}-\d{2}T' -and
                [string]::CompareOrdinal($_.Substring(0, 27), $launchLabel) -ge 0
        }
    }
}
try {
    Wait-Observation 100 {
        $s = Read-Status "$data/runtime-startup.json"
        $s.processId -eq $child.Id -and $s.hostState -eq 'FirstTickReturned'
    } 'first host tick'
    Wait-Observation 55 {
        $hostStatus = Read-Status "$data/status.json"
        $session = if ($hostStatus) { $hostStatus.diagnostics.SessionId }
        $hostStatus.stopped -eq $false -and $hostStatus.commandReceiptVersion -eq 1 -and
            ![string]::IsNullOrWhiteSpace($session) -and
            [bool](Read-RunLog | Select-String -SimpleMatch "diagnostic session $session.")
    } 'current game command mailbox'
    foreach ($plugin in @($commandProbe, 'probe.stock-official-play')) {
        & "$Repo/scripts/Send-HostCommand.ps1" -GameDirectory $game -Action enable -PluginId $plugin -WaitSeconds 45 *> "$Out/enable-$plugin.log"
        Get-Content "$Out/enable-$plugin.log" -Tail 2
    }
    Wait-Observation 100 { [bool](Read-RunLog | Select-String -SimpleMatch 'Game data validated:') } 'chart catalog'
    if ($WithSamples) {
        foreach ($id in 'sample.live-info','sample.hook-monitor','sample.judgement-analysis','sample.play-keys') {
            $result = & "$Repo/scripts/Send-HostCommand.ps1" -GameDirectory $game -Action enable -PluginId $id -WaitSeconds 60 -AwaitActivation
            $result | Out-File -FilePath "$Out/enable-$id.log"
            if (!$result.Succeeded) { throw "Failed to activate $id ($($result.Outcome))." }
        }
    }
    python "$Repo/scripts/diagnostics/official_play.py" $data $chart --require-controls --wait-ready 45 --timeout 95 1> "$Out/play.json" 2> "$Out/play-stderr.log"
    if ($LASTEXITCODE -ne 0) { throw "The official Play CLI exited $LASTEXITCODE." }
    $run = (Read-Status "$Out/play.json").RunId
    if (!$run) { throw 'The Play probe did not report a run ID.' }
    $statusFile = "$data/plugin-storage/storage/plugin-probe.r14.official-control/data/runtime-module-proof/control-status.json"
    Wait-Observation 80 {
        $s = Read-Status $statusFile
        $s.state.observedRunId -ceq $run -and $s.state.paused -eq $true -and
            [bool]($s.state.operations | Where-Object { $_.action -ceq 'Retry' -and $_.ready -eq $true })
    } 'live pause menu accepting original Retry'
    $before = Read-Status $statusFile
    if ($before.state.operations | Where-Object { $_.action -in @('Seek','SetSpeed') -and $_.supported -eq $true }) { throw 'Value controls still enabled.' }
    $send = @{
        GameDirectory = $game
        ProbeId = $commandProbe
        ExpectedRunId = $run
        ExpectedProbeSessionId = $before.sessionId
        ExpectedGeneration = $before.state.controllerGeneration
        Action = 'retry'
        WaitSeconds = 65
        BeforeStatusPath = "$Out/retry-before.json"
        RequestPath = "$Out/retry-request.json"
        ReceiptPath = "$Out/retry-receipt.json"
    }
    & "$Repo/scripts/Send-ProbeControl.ps1" @send *> "$Out/retry-console.log"
    $receipt = Read-Status "$Out/retry-receipt.json"
    if (!$receipt.result.success -or $receipt.action -cne 'retry') { throw 'No successful original Retry receipt.' }
    Wait-Observation 100 {
        $s = Read-Status $statusFile
        $s.sessionId -ceq $before.sessionId -and $s.state.observedRunId -and $s.state.observedRunId -cne $run -and
            $s.state.timeReady -and $s.state.playing -and !$s.state.paused
    } 'new playing run'
    $after = Read-Status $statusFile
    $next = $after.state.observedRunId
    $after | ConvertTo-Json -Depth 12 | Set-Content "$Out/retry-after.json"
    # The command mailbox can publish its update before the diagnostic writer flushes.
    Wait-Observation 15 {
        [bool](Read-RunLog -IncludeHistory | Select-String -SimpleMatch "RunStarted { RunId = $next, ChartId = $chart,")
    } 'RunStarted associated with exactly the restarted chart'
    function Read-NextTimes {
        foreach ($line in (Read-RunLog | Select-String -SimpleMatch 'N2StockPlayback SAMPLE ')) {
            $s = ($line.Line -split 'N2StockPlayback SAMPLE ', 2)[1] | ConvertFrom-Json
            if ($s.runId -ceq $next -and $s.clockRunId -ceq $next -and $s.chartId -ceq $chart -and $s.playing -and !$s.paused -and $s.sameRunAndGeneration -and $null -ne $s.progressSeconds) { $s }
        }
    }
    Wait-Observation 45 {
        $pair = @(Read-NextTimes)
        $pair.Count -ge 2 -and $pair[-1].progressSeconds -gt $pair[0].progressSeconds -and $pair[-1].progressSeconds -ge 18
    } 'advancing game time on the restarted chart'
    $pair = @(Read-NextTimes)
    $pair | ConvertTo-Json -Depth 8 | Set-Content "$Out/retry-samples.json"
    $events = @(Read-RunLog -IncludeHistory)
    $end = @($events | Where-Object { $_ -like "*Observed lifecycle RunEnded:*run=$run;*Original NormalModeInLevelController.Retry*" })
    $start = @($events | Select-String -SimpleMatch "RunStarted { RunId = $next, ChartId = $chart,")
    if ($end.Count -ne 1 -or $start.Count -ne 1 -or [string]::CompareOrdinal($end[0].Substring(0,27),$start[0].Line.Substring(0,27)) -ge 0) {
        throw 'Expected one original Retry cancellation followed by one new chart start.'
    }
    Write-Output "PASS same chart, new run, advancing game clock $($pair[0].progressSeconds) -> $($pair[-1].progressSeconds)"

    function Send-RunControl([string]$Action) {
        Wait-Observation 30 {
            $s = Read-Status $statusFile
            $s.sessionId -ceq $before.sessionId -and $s.state.observedRunId -ceq $next -and
                $s.state.controllerGeneration -eq $after.state.controllerGeneration -and
                [bool]($s.state.operations | Where-Object { $_.action -ieq $Action -and $_.ready -eq $true })
        } "original $Action ready on the restarted chart"
        $command = $send.Clone()
        $command.ExpectedRunId = $next
        $command.ExpectedGeneration = $after.state.controllerGeneration
        $command.Action = $Action
        $command.BeforeStatusPath = "$Out/$Action-before.json"
        $command.RequestPath = "$Out/$Action-request.json"
        $command.ReceiptPath = "$Out/$Action-receipt.json"
        & "$Repo/scripts/Send-ProbeControl.ps1" @command *> "$Out/$Action-console.log"
        $answer = Read-Status $command.ReceiptPath
        if (!$answer.result.success -or $answer.action -ine $Action) { throw "No successful original $Action receipt." }
    }
    if ($FinishAction -eq 'Back') {
        Send-RunControl 'pause'
        Send-RunControl 'back'
    } elseif ($FinishAction -eq 'Skip') {
        Send-RunControl 'skip'
    } elseif ($FinishAction -eq 'Resume') {
        Send-RunControl 'pause'
        Send-RunControl 'resume'
        Wait-Observation 25 {
            $s = Read-Status $statusFile
            $s.state.observedRunId -ceq $next -and $s.state.playing -and !$s.state.paused
        } 'resumed playback on the same run'
        Write-Output 'PASS original pause and resume on same run'
    }
    if ($FinishAction -in 'Back', 'Skip', 'Result') {
        $expected = switch ($FinishAction) {
            'Back' { "*Observed lifecycle RunEnded:*run=$next;*PauseUIControl.Back*" }
            'Skip' { "*Observed lifecycle RunEnded:*run=$next;*Skip*" }
            'Result' { "*RunFinished { RunId = $next, ChartId = $chart,*AssociatedWithObservedStart = True*" }
        }
        $limit = if ($FinishAction -eq 'Result') { 270 } else { 40 }
        Wait-Observation $limit { [bool](Read-RunLog | Where-Object { $_ -like $expected }) } "matching $FinishAction event"
        $received = @(Read-RunLog -IncludeHistory | Where-Object { $_ -like $expected })
        if ($received.Count -ne 1) { throw "Duplicate or missing $FinishAction event." }
        Write-Output "PASS original $FinishAction matched exactly one run event"
    }
} finally {
    foreach ($name in @('runtime-startup.json', 'status.json')) {
        if (Test-Path -LiteralPath "$data/$name") { Copy-Item -LiteralPath "$data/$name" -Destination "$Out/$name" }
    }
    Read-RunLog -IncludeHistory | Set-Content -LiteralPath "$Out/toolbox.log"
    if (!$child.HasExited) {
        $owned = Get-Process -Id $child.Id -ErrorAction SilentlyContinue
        $exe = (Resolve-Path -LiteralPath "$game/Rizline.exe").Path
        if ($owned -and $owned.Path -ieq $exe -and [RizControlProbeWindow]::RequestClose([uint32]$child.Id)) {
            $null = $child.WaitForExit(20000)
        }
    }
    [pscustomobject]@{
        processId = $child.Id
        closed = $child.HasExited
        exitCode = if ($child.HasExited) { $child.ExitCode } else { $null }
    } | ConvertTo-Json -Compress | Set-Content -LiteralPath "$Out/closure.json"
    if (!$child.HasExited) { throw "The isolated game window did not close, PID $($child.Id)." }
}
