#requires -Version 7.2
# Activation can be published before a Basic mod receives its first FrameUpdate.
# Compare only independent, post-update snapshots from the same menu generation.
function Get-BasicMenuSample($Status, [long]$Menu, [string[]]$Ids) {
    if ($Status.stopped -or $Status.scene -cne 'LevelList' -or $Status.sceneGeneration -ne $Menu -or
        $Status.developer.RunId -or $Status.statusCapture.TruncatedValues -ne 0 -or
        $Status.performance.DroppedSeriesSamples -ne 0 -or !$Status.performance.SessionId) {
        throw 'Expected a complete, idle LevelList snapshot for the same menu.'
    }
    $frames=[ordered]@{}
    $owned=foreach ($id in ($Ids | Sort-Object)) {
        $resources=@($Status.pluginResources | Where-Object PluginId -ceq $id)
        $callbacks=@($Status.performance.Callbacks | Where-Object {
            $_.Owner -ceq $id -and $_.Operation -ceq 'event:RizToolbox.Sdk.FrameUpdate'
        })
        if ($resources.Count -ne 1 -or $callbacks.Count -ne 1 -or $null -eq $callbacks[0].TotalSamples) {
            throw "Missing or ambiguous Basic measurement for $id."
        }
        $frames[$id]=[long]$callbacks[0].TotalSamples
        $row=$resources[0]
        if ($row.Scopes -lt 1 -or $null -eq $row.RetainedOwnedResources -or $null -eq $row.CachedServiceViews) {
            throw "Incomplete scope ownership for $id."
        }
        "$($row.Scopes)/$($row.RetainedOwnedResources)/$($row.CachedServiceViews)"
    }
    [pscustomobject]@{
        revision=[long]$Status.revision; tick=[long]$Status.lastCompletedHostTickSequence
        collector=$Status.performance.SessionId; captured=[DateTimeOffset]$Status.performance.CapturedAtUtc
        generation=$Menu; frames=$frames; owned=$owned -join ','; process=$Status.processResources
    }
}

function Test-BasicMenuProgress($Before,$After) {
    if ($After.collector -cne $Before.collector -or $After.generation -ne $Before.generation -or
        $After.process.processId -ne $Before.process.processId -or $After.revision -lt $Before.revision -or
        $After.tick -lt $Before.tick -or $After.captured -lt $Before.captured) {
        throw 'Basic measurements crossed a session, scene or counter reset.'
    }
    $advanced=$After.revision -gt $Before.revision -and $After.tick -gt $Before.tick
    foreach ($id in $Before.frames.Keys) {
        if (!$After.frames.Contains($id) -or $After.frames[$id] -lt $Before.frames[$id]) {
            throw "Frame counter lost for $id."
        }
        if ($After.frames[$id] -eq $Before.frames[$id]) { $advanced=$false }
    }
    # Basic polls the scene once a second. Demand proof of another update
    # after the full interval, independent of all resource count values.
    $advanced -and ($After.captured - $Before.captured).TotalSeconds -gt 1
}

function Assert-BasicMenuOwnership($First,$Second,[string]$Baseline) {
    if (!(Test-BasicMenuProgress $First $Second)) {throw 'No independent, post-update sample.'}
    if ($First.owned -cne $Second.owned -or ($Baseline -and $Second.owned -cne $Baseline)) {
        throw "Basic ownership changed after updates. Baseline $Baseline, observed $($First.owned) -> $($Second.owned)."
    }
}
