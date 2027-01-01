#requires -Version 7.2
# Shared by isolated game probes. Close only their own Unity window.
if (!('RizControlProbeWindow' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'RizControlProbeWindow.cs')
}
function Assert-IsolatedSteamClient {
    # Steam may relaunch the installed game when the isolated copy starts
    # without a client. A pending steam.exe launch request is not a client.
    $client = Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\Valve\Steam\ActiveProcess' -Name pid -ErrorAction SilentlyContinue
    if (!$client -or $client -notin @(Get-Process -Name steam -ErrorAction SilentlyContinue | ForEach-Object Id)) {
        throw 'Start the Steam client before launching the isolated LOCAL fixture.'
    }
}
function Read-Status($path,[switch]$Wait,[string]$CopyTo) {
    # A Windows replacement can briefly hide the path or deny sharing.
    # Only retry opening the source. Never retry parsing, writing or commands.
    if ($Wait) { $timer=[Diagnostics.Stopwatch]::StartNew() }
    do {
        try {
            $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
            break
        } catch [IO.FileNotFoundException] {
        } catch [IO.DirectoryNotFoundException] {
        } catch [IO.IOException] {
            if (!$IsWindows -or $_.Exception.GetBaseException().HResult -ne 0x80070020) { throw }
        }
        if (!$Wait) { return }
        # Match the command sender's budget for a two-second status tick.
        if ($timer.ElapsedMilliseconds -ge 3000) { throw "Host status missing or busy after 3000 ms: $path" }
        Start-Sleep -Milliseconds 25
    } while ($true)
    try {
        if ($CopyTo) {
            # Keep the original bytes for independent validation after shutdown.
            $target=[IO.File]::Open($CopyTo,'CreateNew','Write','None')
            try { $stream.CopyTo($target) } finally { $target.Dispose() }
            return
        }
        $reader=[IO.StreamReader]::new($stream)
        try { $text=$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
    $text | ConvertFrom-Json -ErrorAction Stop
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
function Close-IsolatedGame($child,[string]$game,[string]$Out,[ValidateRange(1,180)][int]$ExitWaitSeconds=20,
    [RizControlProbeWindow]$TestDesktop=$null) {
    if (!$child.HasExited) {
        $owned = Get-Process -Id $child.Id -ErrorAction SilentlyContinue
        $exe = (Resolve-Path -LiteralPath "$game/Rizline.exe").Path
        if ($owned -and $owned.Path -ieq $exe -and !$child.HasExited -and [RizControlProbeWindow]::RequestClose([uint32]$child.Id,$TestDesktop)) {
            $null = $child.WaitForExit(1000 * $ExitWaitSeconds)
        }
    }
    [pscustomobject]@{
        processId = $child.Id
        closed = $child.HasExited
        exitCode = if ($child.HasExited) { $child.ExitCode } else { $null }
    } | ConvertTo-Json -Compress | Set-Content -LiteralPath "$Out/closure.json"
    if (!$child.HasExited) { throw "The isolated game window did not close, PID $($child.Id)." }
}
