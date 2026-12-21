#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Cli,
    [Parameter(Mandatory)] [string] $Project,
    [switch] $Preview
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'CreatorWatch.Common.ps1')
if (Test-Path -LiteralPath $Project) { throw 'Use a fresh directory for the watch test.' }
& dotnet $Cli new $Project --template timing --id studio.timing
if ($LASTEXITCODE) { throw 'Could not create the watch test project.' }
$entry = Join-Path $Project 'Plugin.cs'
$manifest = Join-Path $Project 'plugin.json'
$original = [IO.File]::ReadAllText($entry)
$contract = [IO.File]::ReadAllText($manifest)
Initialize-EditorSaveFixture $Project
$sentinel = Join-Path $Project 'no game here'
$options = @('--offline')
if ($Preview) { $options += '--preview' }
$watcher = Start-CreatorWatch $Cli $Project $options $sentinel
$errors = $watcher.StandardError.ReadToEndAsync()
function Read-CompiledHash([string] $word,[string] $cycle) {
    if (!$cycle) { $cycle = Read-CreatorCycle $watcher }
    $published = [regex]::Matches($cycle,'Compiled studio\.timing \| SHA-256 ([a-f0-9]{64})')
    if ($published.Count -ne 1) {
        throw "Expected one checked DLL from the Creator watch. $cycle"
    }
    $hash = $published[0].Groups[1].Value
    if ($Preview) {
        foreach ($line in @('Loaded SDK mod: studio.timing', "[offline-1] result: $word 3    Late 1",
                "[offline-1] LOCAL: $word 3    Late 1", '[offline-2] result: 本局未采集到判定数据',
                '[offline-2] LOCAL: 本局未采集到判定数据', 'Completed 2 synthetic runs.')) {
            if (!$cycle.Contains($line)) { throw "Preview missing '$line'. $cycle" }
        }
    } elseif ($cycle.Contains('Loaded SDK mod:') -or $cycle.Contains('synthetic runs')) {
        throw 'Compile-only watch executed the mod.'
    }
    return $hash
}
try {
    $first = Read-CompiledHash 'Fast'
    if ($Preview) {
        [IO.File]::WriteAllText($entry,$original.Replace('$"Fast {t.Fast}    Late {t.Late}"',
            'throw new System.Exception("Preview failure")'))
        $failed = Read-CreatorCycle $watcher
        if (!$failed.Contains('Preview failure') -or !$failed.Contains('[offline-2] result: 本局未采集到判定数据') -or
            $failed.Contains('Completed 2 synthetic runs.')) { throw "Preview callback failure was hidden. $failed" }
    }
    # A real compiler error must leave the watcher alive. An atomic editor save
    # then restores valid code with a visibly different compiled string.
    [IO.File]::WriteAllText($entry,"#error WatchRecovery")
    $bad = Read-CreatorCycle $watcher
    if (!$bad.Contains('WatchRecovery') -or $bad.Contains('Compiled studio.timing')) {
        throw "The invalid edit did not fail as expected. $bad"
    }
    $draft = Join-Path $Project 'editor.saving'
    [IO.File]::WriteAllText($draft,$original.Replace('Fast {t.Fast}', 'Early {t.Fast}'))
    [IO.File]::Move($draft,$entry,$true)
    $next = Read-CompiledHash 'Early'
    if ($next -eq $first) { throw 'The corrected save failed to update the DLL.' }

    # Re-saving identical source must not report a fresh DLL or trigger a host call.
    [IO.File]::WriteAllText($entry,[IO.File]::ReadAllText($entry))
    $same = Read-CreatorCycle $watcher
    if (!$same.Contains('No DLL change.') -or $same.Contains('Loaded SDK mod:')) { throw "An unchanged build was published. $same" }
    Write-OverlappingEdits $Project ($original.Replace('Fast {t.Fast}', 'Draft {t.Fast}')) ($original.Replace('Fast {t.Fast}', 'Latest {t.Fast}'))
    $superseded = Read-CreatorCycle $watcher
    if (!$superseded.Contains('Skipped outdated DLL.') -or $superseded.Contains('Draft 3') -or
        $superseded.IndexOf('Compiled studio.timing') -lt $superseded.IndexOf('Skipped outdated DLL.')) {
        throw "Outdated build was accepted. $superseded"
    }
    $latest = Read-CompiledHash 'Latest' $superseded
    if ($latest -eq $first -or $latest -eq $next) { throw 'The last save was lost.' }
    # The event which caused the retry must not leave a phantom third build.
    [IO.File]::WriteAllText($entry,$original)
    if ((Read-CompiledHash 'Fast') -ne $first) { throw 'Save after the overlap did not restore the first build.' }
    Write-Output 'PASS overlapping editor saves discard the intermediate build and publish the latest source'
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
    if ($Preview) {
        if (!$errors.Result.Contains('Preview failed.')) { throw 'No error reported for failed preview.' }
        Write-Output 'PASS Creator SDK preview, two result layouts, callback failure and recovery'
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
