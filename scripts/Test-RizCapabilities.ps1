#requires -Version 7.2
[CmdletBinding()]
param([string]$Reader=(Join-Path $PSScriptRoot 'Get-RizCapabilities.ps1'))
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$dir=New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))
try {
    $path=Join-Path $dir 'status.json'
    $before=Join-Path $dir 'before.json'
    $source=@{
        stopped=$false; statusCapture=@{TruncatedValues=0}; scene='Game'; revision=3; sdkVersion='1.8.0'
        gameBuild=@{Fingerprint=('a'*64);GameVersion='Steam build 27110683'}
        requiredCapabilitiesRequested=@('catalog')
        adapterModules=@(foreach ($name in 'catalog','controls','extra') {
            @{Manifest=@{Id="adapter.$name";Capabilities=@($name);SupportedScenes=@('Game')};
              State=@{catalog=1;controls=5;extra=2}[$name]; VerificationTier=1}
        })
        capabilityDetails=@(foreach ($name in 'catalog','controls','extra') {
            @{Id=$name;Available=($name -eq 'catalog'); Version='1.0'; Stability=2;UnavailableReason=$null
              Operations=@(@{Id='read';Thread=2;Observation=1;SamplingIntervalSeconds=$null;Cleanup=1
                  ModifiesGameplay=$false;SupportedScenes=@('Game');Description='Read snapshot.'})}
        })
    }
    function Save-Input { $source | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $path }
    Save-Input
    $first=& $Reader -StatusPath $path -HistoryDirectory $dir.FullName
    $rows=$first.snapshot.capabilities
    if (($rows.state -join ',') -cne 'Available,Dormant,Unsupported' -or $rows[0].operations[0].thread -cne 'MainThread' -or
        !$rows[0].requested -or $rows[0].scenes[0] -cne 'Game' -or $first.changes.Count) {throw 'Capability report failed.'}
    & $Reader -StatusPath $path -Json | Set-Content -LiteralPath $before
    if ((& $Reader -StatusPath $path -CompareTo $before).changes.Count) {throw 'Unchanged report did not round trip.'}
    try { $null=& $Reader -StatusPath $before -Overview; throw 'Accepted a non-live overview.' }
    catch { if ($_.Exception.Message -notlike 'Overview requires*') { throw } }
    $manifest=Join-Path $dir.FullName 'plugin.json'
    $plugin=@{id='fixture.filtered'; minSdk='1.8.0'; maxSdkExclusive='2.0'
        requiredCapabilities=@('controls','catalog','extra','Catalog')}
    $plugin | ConvertTo-Json | Set-Content -LiteralPath $manifest
    $filtered=& $Reader -StatusPath $before -PluginManifest $manifest -Json | ConvertFrom-Json -Depth 20
    if ($filtered.plugin.id -cne $plugin.id -or !$filtered.plugin.sdkInRange -or
        ($filtered.plugin.required.state -join ',') -cne 'Dormant,Available,Unsupported,Missing' -or
        ($filtered.plugin.required.id -join ',') -cne ($plugin.requiredCapabilities -join ',') -or
        $filtered.plugin.required[1].operations[0].thread -cne 'MainThread' -or $filtered.snapshot.capabilities.Count -ne 3) {
        throw 'Plugin requirements lost state, operation, order or ordinal identity.'
    }
    foreach ($bounds in @(@('1.7','1.8.0'),@('1.8.1','2.0'))) {
        @{id=$plugin.id; minSdk=$bounds[0]; maxSdkExclusive=$bounds[1]} | ConvertTo-Json | Set-Content -LiteralPath $manifest
        $outside=(& $Reader -StatusPath $path -PluginManifest $manifest).plugin
        if ($outside.sdkInRange -or $outside.required.Count -ne 0) { throw 'SDK bounds or absent requirements were ignored.' }
    }
    foreach ($bad in @(
        '{"id":"bad","minSdk":"2.0","maxSdkExclusive":"2.0"}',
        '{"id":"bad","minSdk":"1.0","requiredCapabilities":["same","same"]}',
        '{"id":"bad","minSdk":"1.0","requiredCapabilities":"catalog"}',
        '{"id":"bad","minSdk":"1.0","minSdk":"1.8.0"}',
        '{"id":"bad","minSdk":"1.0","requiredCapabilities":[false]}',
        '{"id":"bad","minSdk":"1.0","requiredCapabilities":[" "]}',
        (' ' * 65537 + '{"id":"bad","minSdk":"1.0"}')
    )) {
        [IO.File]::WriteAllText($manifest,$bad)
        $refused=$false
        try { $null=& $Reader -StatusPath $path -PluginManifest $manifest }
        catch { $refused=$true }
        if (!$refused) { throw 'Invalid plugin requirement was accepted.' }
    }
    $plugin | ConvertTo-Json | Set-Content -LiteralPath $manifest
    $source.runtime=@{Mode='Developer'}
    $source.processResources=@{processId=753}
    $source.diagnostics=@{SnapshotAt='2026-12-14T01:00:01Z';QueueDropped=1}
    $source.dispatcher=@{Pending=3}
    $source.sceneGeneration=8
    $source.developer=@{phase='Paused'; RunId='fixture-run'; ChartId='chart.test'; ControllerObserved=$true
        InformationObserved=$true; Paused=$true; changes=@(@{Revision=40; SceneGeneration=8; kind='Paused'
        phase='Paused'; source='SampledGameState'; endReason=$null})}
    $source.plugins=@(@{Id='broken'; State=4; DesiredEnabled=$true; LastError="bad`ncommand"})
    $source.pluginResources=@(@{PluginId='broken';Scopes=1;RetainedOwnedResources=2;CachedServiceViews=3})
    $source.performance=@{Callbacks=@(foreach ($v in 1..12) {
        @{Owner='host'; Operation="callback-$v"; WindowSamples=5; P95Milliseconds=.1; P99Milliseconds=$v
          WindowMaximumMilliseconds=15; SamplesAtLeast50Milliseconds=7}
    })}
    Save-Input
    $report=& $Reader -StatusPath $path -HistoryDirectory $dir.FullName -Overview -PluginManifest $manifest -Json | ConvertFrom-Json -Depth 30
    $view=$report.overview
    if ($report.plugin.id -cne $plugin.id -or $view.gameplay.changes[0].kind -cne 'Paused' -or $view.process -ne 753 -or $view.timings.Count -ne 8 -or
        $view.timings[0].Operation -cne 'callback-12' -or $view.plugins[0].state -cne 'Faulted' -or
        $view.plugins[0].resources -ne 2 -or $view.capabilityCounts.Dormant -ne 1) {throw 'Wrong Developer overview.'}
    $lines=(& $Reader -StatusPath $path -Overview -PluginManifest $manifest) -join "`n"
    if ($lines -notmatch 'fixture.filtered' -or $lines -notmatch 'Missing' -or $lines -notmatch 'bad command' -or $lines -notmatch 'Controller=True' -or $lines -notmatch 'callback-12') { throw 'Unreadable overview.' }
    $saved=Get-Content -LiteralPath (Join-Path $dir.FullName ("capabilities-"+('a'*64)+'.json')) -Raw
    if ($saved.Contains('fixture-run') -or $saved.Contains('broken') -or $saved.Contains('fixture.filtered')) {throw 'Developer data leaked into capability history.'}
    $source.gameBuild.Fingerprint='b'*64
    $source.capabilityDetails[0].Available=$false
    $source.adapterModules[0].State=2
    $source.capabilityDetails[1].Operations[0].Thread=1
    $source.capabilityDetails[2].Id='new'
    Save-Input
    $next=& $Reader -StatusPath $path -HistoryDirectory $dir.FullName
    if ($next.comparedBuild.Fingerprint -cne ('a'*64) -or ($next.changes.id -join ',') -cne 'catalog,controls,extra,new' -or
        $next.changes[0].after -cne 'Unsupported' -or ($next.changes[1].changes -join ',') -cne 'operations' -or
        ($next.changes[2].changes -join ',') -cne 'Removed' -or ($next.changes[3].changes -join ',') -cne 'Added') {
        throw 'Version delta did not preserve per-capability changes.'
    }
    $source.statusCapture.TruncatedValues=1
    Save-Input
    try { $null=& $Reader -StatusPath $path; throw 'Accepted truncated status.' }
    catch { if ($_.Exception.Message -notlike 'Incomplete host status*') {throw} }
    'Capability snapshots, plugin requirements, overview, history, diff and incomplete-status rejection passed.'
} finally {
    if ($dir.Parent.FullName -ceq ([IO.DirectoryInfo][IO.Path]::GetTempPath()).FullName.TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
