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
function Read-Status($path) {
    # Release the file before decoding. The host may replace even a large
    # Developer snapshot while the diagnostic client is reading it.
    try {
        $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
        try {
            $reader=[IO.StreamReader]::new($stream)
            try { $text=$reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        $text | ConvertFrom-Json -ErrorAction Stop
    } catch [IO.FileNotFoundException] {
    } catch [IO.DirectoryNotFoundException] {
    } catch [IO.IOException] {
        if (!$IsWindows -or $_.Exception.GetBaseException().HResult -ne 0x80070020) { throw }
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
