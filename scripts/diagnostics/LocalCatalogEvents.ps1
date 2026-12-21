#requires -Version 7.2

# toolbox.log can rotate between a resume request and the next polling tick.
# Read all segments for this exact run, including an incomplete final write on
# the next poll. The independent result verifier still checks the full stream.
function Read-LocalSessionLog([string]$DataRoot, [string]$SessionId, [string[]]$Patterns) {
    if ($SessionId -cnotmatch '^[0-9]{8}T[0-9]{9}Z-[0-9a-f]{32}$') {
        throw 'Unexpected LOCAL session.'
    }
    $root = Join-Path $DataRoot "diagnostics/$SessionId"
    if (!(Test-Path -LiteralPath $root -PathType Container)) { return }
    $sequence = 0L
    foreach ($file in Get-ChildItem -LiteralPath $root -Filter 'events-*.jsonl' -File | Sort-Object Name) {
        foreach ($match in Select-String -LiteralPath $file.FullName -SimpleMatch -CaseSensitive -Pattern $Patterns) {
            try { $row = ConvertFrom-Json -InputObject $match.Line -AsHashtable -ErrorAction Stop }
            catch {
                # A writer may currently be appending this line. Never count it.
                if (!$match.Line.TrimEnd().EndsWith('}')) { continue }
                throw
            }
            if ($row.sessionId -cne $SessionId -or $row.eventCode -cne 'log' -or
                $row.message -isnot [string]) { continue }
            if ($row.sequence -isnot [long] -or $row.sequence -le $sequence) { throw 'Out-of-order LOCAL event.' }
            $sequence = $row.sequence
            $owner = if ($row.Contains('context') -and $null -ne $row.context -and $row.context.Contains('pluginId')) {
                $row.context.pluginId
            }
            # Preserve the original ISO offset even on PowerShell versions
            # that convert JSON timestamps to a machine-local DateTime.
            if ($match.Line -cnotmatch '"timestamp"\s*:\s*"([^"]+)"') { throw 'Missing LOCAL event timestamp.' }
            [pscustomobject]@{
                Owner=$owner; Sequence=$sequence; Message=$row.message
                Line="$($Matches[1]) [$($row.level)] $($row.message)"
            }
        }
    }
}

function Test-LocalFixtureProgress([object[]]$Events, [ValidateSet('waiting','selected')][string]$Target) {
    # A single poll can span both selection and a short completed run.
    # Only fail here if the run ended before the requested milestone.
    foreach ($eventRow in $Events) {
        if ($eventRow.Kind -ceq $Target) { return $true }
        if ($eventRow.Kind -ceq 'finished') {
            throw "LOCAL fixture ended before $Target. $($eventRow.Line)"
        }
    }
    return $false
}

function Read-LocalFixtureEvents([string]$DataRoot, [string]$SessionId, [string]$Tag) {
    if ($Tag -cnotmatch '^[0-9a-f]{32}$') { throw 'Unexpected LOCAL probe tag.' }
    $prefix = "[fixture.local-catalog] $Tag "
    foreach ($row in Read-LocalSessionLog $DataRoot $SessionId $prefix) {
        if ($row.Owner -cne 'fixture.local-catalog' -or
            !$row.Message.StartsWith($prefix, [StringComparison]::Ordinal)) { continue }
        $message = $row.Message.Substring($prefix.Length)
        $kind = if ($message -ceq 'waiting for folder import') { 'waiting' }
                elseif ($message -ceq 'selected') { 'selected' }
                elseif ($message.StartsWith('running ', [StringComparison]::Ordinal) -or
                        $message.StartsWith('interrupted ', [StringComparison]::Ordinal)) { 'running' }
                elseif ($message.StartsWith('resume requested ', [StringComparison]::Ordinal)) { 'resume' }
                elseif ($message.StartsWith('finished ', [StringComparison]::Ordinal)) { 'finished' }
                else { 'other' }
        [pscustomobject]@{ Kind=$kind; Sequence=$row.Sequence; Line=$row.Line }
    }
}

# Convenience logs for the author. The verifier reads the original JSONL.
function Export-LocalSessionLog([string]$DataRoot, [string]$SessionId, [string]$OutputDirectory) {
    $patterns = 'LOCAL', 'LocalRun', 'LocalResultDisplayed', 'LocalCatalogProbe', 'fixture.local', 'local-run-protection'
    $rows = @(Read-LocalSessionLog $DataRoot $SessionId $patterns)
    $rows | ForEach-Object Line | Set-Content -LiteralPath "$OutputDirectory/trace.log" -Encoding utf8
    $rows | Where-Object { !$_.Owner -and $_.Message.StartsWith('LOCAL transition ', [StringComparison]::Ordinal) } |
        ForEach-Object Line | Set-Content -LiteralPath "$OutputDirectory/transition.log" -Encoding utf8
}
