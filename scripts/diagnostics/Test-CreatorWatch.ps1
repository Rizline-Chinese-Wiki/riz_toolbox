#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Cli,
    [Parameter(Mandatory)] [string] $Project
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $Project) { throw 'Use a fresh directory for the watch test.' }
& dotnet $Cli new $Project --template timing --id studio.timing
if ($LASTEXITCODE) { throw 'Could not create the watch test project.' }
$entry = Join-Path $Project 'Plugin.cs'
$manifest = Join-Path $Project 'plugin.json'
$original = [IO.File]::ReadAllText($entry)
$contract = [IO.File]::ReadAllText($manifest)
$sentinel = Join-Path $Project 'no game here'
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.StandardOutputEncoding = [Text.Encoding]::UTF8
$start.Environment['RIZ_GAME'] = $sentinel
foreach ($a in @($Cli,'dev',$Project,'--offline')) { $start.ArgumentList.Add($a) }
$watcher = [Diagnostics.Process]::Start($start)
$errors = $watcher.StandardError.ReadToEndAsync()
function Read-WatchCycle {
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    $output = [Collections.Generic.List[string]]::new()
    while ($true) {
        $line = $watcher.StandardOutput.ReadLineAsync()
        $remaining = $deadline - [DateTime]::UtcNow
        if ($remaining.TotalSeconds -le 0 -or !$line.Wait($remaining) -or $null -eq $line.Result) {
            throw "Creator watcher did not finish a cycle. $($output -join ' ')"
        }
        if ($line.Result.StartsWith('Watching source changes.')) { return ($output -join [Environment]::NewLine) }
        $output.Add($line.Result)
    }
}
function Read-CompiledHash {
    $cycle = Read-WatchCycle
    if ($cycle -notmatch 'Compiled studio\.timing \| SHA-256 ([a-f0-9]{64})') {
        throw "Expected a checked DLL from the Creator watch. $cycle"
    }
    return $Matches[1]
}
try {
    $first = Read-CompiledHash
    # A real compiler error must leave the watcher alive. An atomic editor save
    # then restores valid code with a visibly different compiled string.
    [IO.File]::WriteAllText($entry,"#error WatchRecovery")
    $bad = Read-WatchCycle
    if (!$bad.Contains('WatchRecovery') -or $bad.Contains('Compiled studio.timing')) {
        throw "The invalid edit did not fail as expected. $bad"
    }
    $draft = Join-Path $Project 'editor.saving'
    [IO.File]::WriteAllText($draft,$original.Replace('Fast {t.Fast}', 'Early {t.Fast}'))
    [IO.File]::Move($draft,$entry,$true)
    $next = Read-CompiledHash
    if ($next -eq $first) { throw 'The corrected save failed to update the DLL.' }

    # Re-saving identical source must not report a fresh DLL or trigger a host call.
    [IO.File]::WriteAllText($entry,[IO.File]::ReadAllText($entry))
    $same = Read-WatchCycle
    if (!$same.Contains('No DLL change.')) { throw "An unchanged build was published. $same" }
    [IO.File]::WriteAllText($manifest,$contract + ' ')
    if (!$watcher.WaitForExit(45000) -or $watcher.ExitCode -ne 1 -or
        !$errors.Result.Contains('Build failed. No DLL was deployed.') -or
        !$errors.Result.Contains('Manifest changed. Restart the watcher.')) {
        throw 'Watcher must stop when the project contract changes.'
    }
    if (Test-Path -LiteralPath $sentinel) { throw 'Offline watch touched the game directory.' }
    if (Get-ChildItem -LiteralPath "$Project/obj/riz-stage" -Force) {
        throw 'The watcher left build stages behind.'
    }
    Write-Output 'PASS Creator offline watch, compiler recovery, editor replacement, unchanged DLL and manifest stop'
}
finally {
    if (!$watcher.HasExited) {
        [IO.File]::WriteAllText($manifest,$contract + ' ')
        if (!$watcher.WaitForExit(30000)) { $watcher.Kill($true); $watcher.WaitForExit() }
    }
    if ($watcher.ExitCode -ne 1 -or !$errors.Result.Contains('Manifest changed.')) {
        [Console]::Error.WriteLine($errors.Result)
    }
    $watcher.Dispose()
    [IO.File]::WriteAllText($entry,$original)
    [IO.File]::WriteAllText($manifest,$contract)
}
