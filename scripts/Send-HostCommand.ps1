#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][ValidateSet('status','enable','disable','reload','set-language','shutdown')][string]$Action,
    [string]$PluginId,
    [string]$Language,
    [ValidateRange(0,300)][int]$WaitSeconds = 0,
    [switch]$AwaitActivation,
    [string]$ExpectedSessionId,
    [string[]]$PluginIds
)
$ErrorActionPreference='Stop'
$Action=$Action.ToLowerInvariant()
if ($ExpectedSessionId -and ($WaitSeconds -le 0 -or $PSBoundParameters.ContainsKey('PluginIds'))) {
    throw 'Session binding requires a single command with a positive timeout.'
}
if ($AwaitActivation -and ($Action -cne 'enable' -or $WaitSeconds -le 0)) {
    throw 'AwaitActivation requires enable and a positive WaitSeconds.'
}
$batch = $PSBoundParameters.ContainsKey('PluginIds')
if ($batch) {
    if ($Action -notin @('enable', 'disable')) { throw 'PluginIds is only used by enable/disable.' }
    if ($PSBoundParameters.ContainsKey('PluginId')) { throw 'Specify either PluginId or PluginIds.' }
    $requestedPluginIds = @($PluginIds -split ',' | ForEach-Object { ([string]$_).Trim() })
    if ($requestedPluginIds.Count -eq 0 -or $requestedPluginIds -contains '') {
        throw 'PluginIds requires one or more non-empty plugin IDs.'
    }
    if (-not $PSBoundParameters.ContainsKey('WaitSeconds')) { $WaitSeconds = 10 }
    if ($WaitSeconds -eq 0) { throw 'Batch commands require WaitSeconds between 1 and 300. No command was sent.' }
} elseif ($Action -in @('enable', 'disable', 'reload')) {
    if ([string]::IsNullOrWhiteSpace($PluginId)) { throw 'enable/disable/reload requires PluginId.' }
} elseif ($PSBoundParameters.ContainsKey('PluginId')) {
    throw 'PluginId is only used by enable/disable/reload.'
}
if ($Action -eq 'reload' -and !$WaitSeconds) { $WaitSeconds = 20 }
if($Action -eq 'set-language'){
    if([string]::IsNullOrWhiteSpace($Language)){throw 'set-language requires Language.'}
}elseif($PSBoundParameters.ContainsKey('Language')){throw 'Language is only used by set-language.'}
$gameRoot=(Resolve-Path -LiteralPath $GameDirectory -ErrorAction Stop).Path
$dataRoot=Join-Path $gameRoot 'BepInEx/RizToolbox'
if(-not(Test-Path -LiteralPath $dataRoot -PathType Container)){throw 'The installed Toolbox data directory is missing.'}
$target=Join-Path $dataRoot 'command.json'
$statusPath=Join-Path $dataRoot 'status.json'
$receiptPath=Join-Path $dataRoot 'command-result.json'

function Read-MailboxJson([string]$Path) {
    # Allow the host to replace its snapshot while this process reads the old one.
    try {
        $stream = [IO.File]::Open($Path, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete')
    } catch [IO.FileNotFoundException] { return $null }
    catch [IO.IOException] {
        # Windows can briefly deny a read while replacing the snapshot.
        if ($IsWindows -and $_.Exception.GetBaseException().HResult -eq 0x80070020) { return $null }
        throw
    }
    try {
        $reader = [IO.StreamReader]::new($stream)
        try { $text = $reader.ReadToEnd() }
        finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
    return ($text | ConvertFrom-Json -AsHashtable -ErrorAction Stop)
}

function Get-ActiveMailboxStatus {
    # Windows file replacement may temporarily hide the path or deny sharing.
    # Retry only an absent read. Never retry a command or an invalid snapshot.
    # With a blocked publisher a missing snapshot can last until the next
    # two-second status tick. Never outwait the caller's per-item budget.
    $maxReadMs = [Math]::Min(3000, 1000 * $WaitSeconds)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $status = Read-MailboxJson $statusPath
        if ($null -ne $status -or $timer.ElapsedMilliseconds -ge $maxReadMs) { break }
        Start-Sleep -Milliseconds 25
    } while ($true)
    if ($status -isnot [Collections.IDictionary] -or $status['stopped'] -isnot [bool] -or $status['stopped'] -or
        $status['commandReceiptVersion'] -isnot [long] -or $status['commandReceiptVersion'] -ne 1 -or
        $status['diagnostics'] -isnot [Collections.IDictionary] -or $status['diagnostics']['SessionId'] -isnot [string] -or
        [string]::IsNullOrWhiteSpace($status['diagnostics']['SessionId'])) {
        $reason = if ($null -eq $status) { "snapshot missing or busy after $maxReadMs ms" }
                  elseif ($status -is [Collections.IDictionary] -and $status['stopped'] -eq $true) { 'host stopped' }
                  else { 'invalid snapshot' }
        throw "Waiting requires an active host status with commandReceiptVersion 1 and a session ID ($reason). No command was sent."
    }
    if ($AwaitActivation -and ($status['revision'] -isnot [long] -or $status['revision'] -lt 0)) {
        throw 'No current host revision. No command was sent.'
    }
    return $status
}

function Assert-MailboxHostNotExited([Collections.IDictionary]$Status) {
    # A normal game exit can leave the last periodic snapshot with stopped=false.
    # Only a missing local PID rules out dispatch. A live PID never proves ownership.
    $resources = $Status['processResources']
    if (!$IsWindows -or $resources -isnot [Collections.IDictionary]) { return }
    $hostProcessId = $resources['processId']
    if ($hostProcessId -isnot [long] -or $hostProcessId -le 0 -or $hostProcessId -gt [int]::MaxValue) { return }

    # Never interpret a remote mailbox or a copied report in this machine's PID space.
    $directory = $Status['diagnostics']['DirectoryPath']
    $sessionId = $Status['diagnostics']['SessionId']
    if ($directory -isnot [string] -or $sessionId -notmatch '^[A-Za-z0-9_-]{1,80}$' -or
        $statusPath -notmatch '^[A-Za-z]:[\\/]') { return }
    try {
        $expected = [IO.Path]::GetFullPath([IO.Path]::Combine($dataRoot, 'diagnostics', $sessionId))
        if (![string]::Equals($directory, $expected, [StringComparison]::OrdinalIgnoreCase)) { return }
        $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($statusPath))
        if ($drive.DriveType -notin [IO.DriveType]::Fixed, [IO.DriveType]::Removable) { return }
        for ($path = $statusPath; $path; $path = [IO.Path]::GetDirectoryName($path)) {
            if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) { return }
        }
    } catch { return }

    try { $process = [Diagnostics.Process]::GetProcessById([int]$hostProcessId) }
    catch {
        if ($_.Exception.GetBaseException() -is [ArgumentException]) {
            throw 'The host process has exited. No command was sent.'
        }
        return
    }
    $process.Dispose()
}

function New-MailboxCommand([string]$RequestedPlugin, [string]$SessionId) {
    $command = [ordered]@{ id = [Guid]::NewGuid().ToString('N'); action = $Action }
    if ($Action -in @('enable', 'disable', 'reload')) { $command.pluginId = $RequestedPlugin }
    if ($Action -eq 'set-language') { $command.language = $Language }
    if ($SessionId) { $command.expectedSessionId = $SessionId }
    return $command
}

function Write-MailboxCommand([Collections.IDictionary]$Command) {
    $temporary = Join-Path $dataRoot ('command.' + $Command['id'] + '.tmp')
    try {
        [IO.File]::WriteAllText($temporary, ($Command | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($temporary, $target, $true)
    } catch {
        [IO.File]::Delete($temporary)
        throw
    }
}

function Wait-MailboxReceipt([Collections.IDictionary]$Command) {
    $id = $Command['id']
    $session = $Command['expectedSessionId']
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    $nextStatusCheck = [TimeSpan]::FromSeconds(1)
    do {
        $receipt = Read-MailboxJson $receiptPath
        if ($receipt -is [Collections.IDictionary] -and $receipt['schemaVersion'] -is [long] -and $receipt['schemaVersion'] -eq 1 -and
            $session -ceq $receipt['sessionId'] -and $id -ceq $receipt['commandId'] -and $Command['action'] -ceq $receipt['action'] -and
            ($null -eq $receipt['pluginId'] -or $receipt['pluginId'] -is [string]) -and $Command['pluginId'] -ceq $receipt['pluginId'] -and
            $receipt['outcome'] -cin @('succeeded','waiting','rejected','failed')) {
            return $receipt
        }
        if ($elapsed.Elapsed -ge $nextStatusCheck) {
            $latest = Read-MailboxJson $statusPath
            if ($latest -is [Collections.IDictionary] -and $latest['diagnostics'] -is [Collections.IDictionary] -and
                $latest['diagnostics']['SessionId'] -and $latest['diagnostics']['SessionId'] -cne $session) {
                throw "The host session changed while waiting for command $id. Its outcome is unknown. No retry was sent."
            }
            $nextStatusCheck = $elapsed.Elapsed.Add([TimeSpan]::FromSeconds(1))
        }
        Start-Sleep -Milliseconds 100
    } while ($elapsed.Elapsed.TotalSeconds -lt $WaitSeconds)
    throw "No matching receipt for command $id within $WaitSeconds seconds. Its outcome is unknown. No retry was sent."
}

function Get-CommandOutcome([Collections.IDictionary]$Receipt, $PriorRevision, [Diagnostics.Stopwatch]$Elapsed) {
    $result=[ordered]@{Outcome=$Receipt['outcome'];Message=$Receipt['errorMessage']}
    if (!$AwaitActivation -or $Receipt['outcome'] -cne 'waiting') { return $result }
    # A periodic snapshot may already be newer than our preflight when the host
    # receives the command. Use the exclusive boundary from its game thread.
    $boundary = $Receipt['activationAfterRevision']
    if ($boundary -isnot [long] -or $boundary -lt $PriorRevision) {
        throw 'No valid activation revision in the waiting receipt. The outcome is unknown. No retry was sent.'
    }
    do {
        $latest = Read-MailboxJson $statusPath
        if ($latest -is [Collections.IDictionary]) {
            if ($latest['stopped'] -ne $false -or $latest['diagnostics']['SessionId'] -cne $Receipt['sessionId']) {
                throw 'Host session ended while waiting for activation. No retry was sent.'
            }
            if ($latest['revision'] -is [long] -and $latest['revision'] -gt $boundary) {
                $rows = @($latest['plugins'] | Where-Object { $_['Id'] -ceq $Receipt['pluginId'] })
                if ($rows.Count -eq 1 -and $rows[0]['State'] -is [long] -and $rows[0]['DesiredEnabled'] -is [bool]) {
                    if ($rows[0]['State'] -eq 2 -and $rows[0]['DesiredEnabled'] -eq $true) {
                        return @{Outcome='succeeded';Message=$null}
                    }
                    if ($rows[0]['State'] -eq 4 -or $rows[0]['DesiredEnabled'] -eq $false) {
                        # The receipt describes initial dispatch, not a later activation failure.
                        $failure=$rows[0]['LastError']
                        if ([string]::IsNullOrWhiteSpace($failure)) {
                            $failure=if (!$rows[0]['DesiredEnabled']) {'Plugin disabled while awaiting activation.'} else {'Plugin activation failed.'}
                        }
                        return @{Outcome='failed';Message=$failure}
                    }
                }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($Elapsed.Elapsed.TotalSeconds -lt $WaitSeconds)
    return $result
}

# Hold the sender lock across all writes and receipt reads in this invocation.
$lockPath = Join-Path $dataRoot 'command-sender.lock'
try {
    $senderLock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
} catch [IO.IOException] {
    throw "Cannot acquire the host command mailbox at '$lockPath'. No command was sent. $($_.Exception.Message)"
}

try {
    $session = $null
    if (-not $batch) {
        $before = $null
        if ($WaitSeconds -gt 0) {
            $status = Get-ActiveMailboxStatus
            $session = $status['diagnostics']['SessionId']
            if ($ExpectedSessionId -and $session -cne $ExpectedSessionId) {
                throw 'Developer session changed. No command was sent.'
            }
            Assert-MailboxHostNotExited $status
            $before = $status['revision']
        }
        $elapsed = [Diagnostics.Stopwatch]::StartNew()
        $command = New-MailboxCommand $PluginId $session
        $id = $command['id']
        Write-MailboxCommand $command
        if ($WaitSeconds -eq 0) {
            return [pscustomobject]@{Id=$id;Action=$Action;CommandPath=$target;StatusPath=$statusPath;Dispatched=$false;
                Message='Command saved. The running host must process it on the game thread; check status.json and toolbox.log for the result.'}
        }
        $receipt = Wait-MailboxReceipt $command
        $final = Get-CommandOutcome $receipt $before $elapsed
        return [pscustomobject]@{
            Id=$id; Action=$Action; CommandPath=$target; StatusPath=$statusPath; Dispatched=$true
            Outcome=$final.Outcome; Succeeded=($final.Outcome -ceq 'succeeded'); Receipt=$receipt; Message=$final.Message
        }
    }

    $batchStopped = $false
    $batchResults = foreach ($requestedPlugin in $requestedPluginIds) {
        $id = $null
        $receipt = $null
        $outcome = 'not-sent'
        if ($batchStopped) {
            $message = 'The batch stopped at an earlier plugin. No command was sent.'
        } else {
            try {
                $status = Get-ActiveMailboxStatus
                $currentSession = $status['diagnostics']['SessionId']
                if ($null -eq $session) {
                    $session = $currentSession
                } elseif ($currentSession -cne $session) {
                    throw "The host session changed before sending a command for '$requestedPlugin'. No command was sent."
                }
                Assert-MailboxHostNotExited $status
                $before = $status['revision']
                $elapsed = [Diagnostics.Stopwatch]::StartNew()
                $command = New-MailboxCommand $requestedPlugin $session
                Write-MailboxCommand $command
                $id = $command['id']
                $outcome = 'unknown'
                $receipt = Wait-MailboxReceipt $command
                $final = Get-CommandOutcome $receipt $before $elapsed
                $outcome = $final.Outcome
                $message = if ($outcome -cne 'succeeded') { $final.Message }
            } catch {
                $message = $_.Exception.Message
            }
            $batchStopped = $outcome -cne 'succeeded'
        }
        [pscustomobject]@{
            PluginId = $requestedPlugin
            Id = $id
            Action = $Action
            SessionId = $session
            Outcome = $outcome
            Succeeded = $outcome -ceq 'succeeded'
            Receipt = $receipt
            Message = $message
        }
    }
} finally {
    $senderLock.Dispose()
}

$batchResults
if ($batchStopped) { exit 1 }
exit 0
