#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Game')]
param(
    [Parameter(Mandatory,ParameterSetName='Game')][string]$GameDirectory,
    [Parameter(Mandatory,ParameterSetName='File')][string]$StatusPath,
    [Parameter(Mandatory,ParameterSetName='Sdk')][string]$SdkDirectory,
    [Parameter(ParameterSetName='Game')][Parameter(ParameterSetName='File')][string]$CompareTo,
    [Parameter(ParameterSetName='Game')][Parameter(ParameterSetName='File')][string]$HistoryDirectory,
    [string]$PluginManifest,
    [Parameter(ParameterSetName='Game')][Parameter(ParameterSetName='File')][switch]$Overview,
    [switch]$Json
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if ($PSCmdlet.ParameterSetName -eq 'Game') {
    $StatusPath=Join-Path $GameDirectory 'BepInEx/RizToolbox/status.json'
}
function Read-CapabilitySnapshot([string]$Path, [ref]$Live) {
    # Bound and parse the same file instance while allowing the host to
    # atomically replace it. Never retry a bad document or a stopped session.
    $full=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try {
            $stream=[IO.File]::Open($full, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete')
            break
        } catch [IO.IOException] {
            $errorCode=$_.Exception.GetBaseException().HResult
            if ($null -eq $Live -or $timer.ElapsedMilliseconds -ge 750 -or
                $errorCode -notin 0x80070002,0x80070020) { throw }
            Start-Sleep -Milliseconds 25
        }
    }
    try {
        if ($stream.Length -gt 32MB) { throw 'Expected one bounded host snapshot.' }
        $reader=[IO.StreamReader]::new($stream)
        try { $text=$reader.ReadToEnd() }
        finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
    $document=$text | ConvertFrom-Json -Depth 50
    if ($document.PSObject.Properties['snapshot']) { $document=$document.snapshot }
    if ($document.PSObject.Properties['kind'] -and $document.kind -ceq 'RizToolbox.Capabilities/1') {
        if (!$document.capabilities -or $document.build.Fingerprint -cnotmatch '^[a-fA-F0-9]{64}$' -or
            @($document.capabilities.id | Sort-Object -Unique).Count -ne @($document.capabilities).Count) {
            throw 'Invalid capability snapshot.'
        }
        return $document
    }
    if ($null -ne $Live) { $Live.Value=$document }
    if ($document.stopped) { throw 'The host stopped. Use a status snapshot captured while the game was open.' }
    if ($document.statusCapture.TruncatedValues -ne 0) { throw 'Incomplete host status. Capability diff would be unreliable.' }
    if ($document.gameBuild.Fingerprint -cnotmatch '^[a-fA-F0-9]{64}$') { throw 'Missing GameAssembly fingerprint.' }
    $providers=@{}
    foreach ($module in $document.adapterModules) {
        foreach ($id in $module.Manifest.Capabilities) {
            if ($providers.ContainsKey($id)) { throw "Duplicate provider for $id" }
            $providers[$id]=$module
        }
    }
    $states='Waiting','Active','Unsupported','Suspended','Disposed','Dormant'
    $tiers='Declared','SymbolVerified','RuntimeProbed','GameplayVerified'
    $rows=foreach ($cap in $document.capabilityDetails | Sort-Object Id) {
        $provider=$providers[$cap.Id]
        $state=if ($cap.Available) {'Available'} elseif (!$provider -or $provider.State -eq 1) {'Unavailable'} else {$states[$provider.State]}
        $ops=foreach ($op in $cap.Operations | Sort-Object Id) {
            [ordered]@{
                id=$op.Id; thread=@('Unknown','Any','MainThread','Background')[$op.Thread]
                observation=@('Unknown','Snapshot','Sampled','DirectCallback','NotApplicable')[$op.Observation]
                sampleSeconds=$op.SamplingIntervalSeconds
                cleanup=@('Unknown','None','EnableScope','Caller','Process')[$op.Cleanup]
                writesGameplay=$op.ModifiesGameplay; scenes=@($op.SupportedScenes); description=$op.Description
            }
        }
        [pscustomobject][ordered]@{
            id=$cap.Id; version=$cap.Version; state=$state
            requested=($document.requiredCapabilitiesRequested -ccontains $cap.Id)
            stability=@('Unknown','Experimental','Stable')[$cap.Stability]
            provider=if ($provider) {$provider.Manifest.Id} else {'host'}
            verification=if ($provider) {$tiers[$provider.VerificationTier]} else {'Host'}
            scenes=if ($provider) {,@($provider.Manifest.SupportedScenes)} else {,@()}
            reason=$cap.UnavailableReason; operations=@($ops)
        }
    }
    if (!$rows -or @($rows.id | Sort-Object -Unique).Count -ne @($rows).Count) { throw 'Missing or duplicate capability ID.' }
    [pscustomobject][ordered]@{
        kind='RizToolbox.Capabilities/1'; build=$document.gameBuild; sdk=$document.sdkVersion
        scene=$document.scene; revision=$document.revision; capabilities=@($rows)
    }
}
# Build this separate view from the same captured revision. Do not put run IDs,
# plugin exceptions or timing samples into capability history.
function Get-HostOverview($Live, $Snapshot) {
    $resources=@{}
    foreach ($row in $Live.pluginResources) { $resources[$row.PluginId]=$row }
    $states='Disabled','Enabling','Enabled','Disabling','Faulted','Waiting'
    $plugins=foreach ($item in $Live.plugins) {
        $owned=$resources[$item.Id]
        [pscustomobject]@{
            id=$item.Id; state=$states[$item.State]; wanted=$item.DesiredEnabled; error=$item.LastError
            scopes=if ($owned) {$owned.Scopes}
            resources=if ($owned) {$owned.RetainedOwnedResources}
            serviceViews=if ($owned) {$owned.CachedServiceViews}
        }
    }
    $costs=@($Live.performance.Callbacks | Where-Object WindowSamples -gt 0 |
        Sort-Object P99Milliseconds -Descending | Select-Object -First 8 Owner,Operation,WindowSamples,
            P95Milliseconds,P99Milliseconds,WindowMaximumMilliseconds,SamplesAtLeast50Milliseconds)
    $counts=[ordered]@{}
    foreach ($group in ($Snapshot.capabilities | Group-Object state)) { $counts[$group.Name]=$group.Count }
    [pscustomobject][ordered]@{
        mode=$Live.runtime.Mode; process=$Live.processResources.processId
        observedAt=$Live.diagnostics.SnapshotAt; scene=$Live.scene; sceneGeneration=$Live.sceneGeneration
        gameplay=if ($Live.PSObject.Properties['developer']) {$Live.developer}
        plugins=@($plugins); capabilityCounts=$counts
        unavailable=@($Snapshot.capabilities | Where-Object { $_.requested -and $_.state -ne 'Available' } |
            Select-Object id,state,reason)
        timings=$costs; dispatcher=$Live.dispatcher
        droppedLogMessages=$Live.diagnostics.QueueDropped
    }
}

function Format-OverviewValue($Value) {
    if ($null -eq $Value) { return '-' }
    $valueText=[string]$Value -replace '[\p{Cc}\p{Cf}]',' '
    if ($valueText.Length -gt 200) { return $valueText.Substring(0,197)+'...' }
    $valueText
}

function Show-HostOverview($View) {
    "RizToolbox  |  $($View.mode)  |  PID $($View.process)  |  $($View.observedAt)"
    "Scene   $(Format-OverviewValue $View.scene)  #$($View.sceneGeneration)"
    $g=$View.gameplay
    if ($g) {
        "Run     $(Format-OverviewValue $g.phase)  $(Format-OverviewValue $g.RunId)  $(Format-OverviewValue $g.ChartId)"
        "Objects Controller=$(Format-OverviewValue $g.ControllerObserved)  LevelInformation=$(Format-OverviewValue $g.InformationObserved)  Paused=$(Format-OverviewValue $g.Paused)"
        foreach ($row in $g.changes) {
            "  #$($row.Revision)  scene $($row.SceneGeneration)  $($row.kind)  $($row.phase)  $($row.endReason)  [$($row.source)]"
        }
    } else { 'Run and object observations require a Developer snapshot.' }
    'Capabilities  ' + (($View.capabilityCounts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join '  ')
    foreach ($row in $View.unavailable) {
        "  $(Format-OverviewValue $row.id)  $($row.state)  $(Format-OverviewValue $row.reason)"
    }
    "Plugins  $($View.plugins.Count) registered"
    foreach ($item in $View.plugins) {
        if ($item.state -eq 'Disabled' -and !$item.error -and !$item.resources -and !$item.wanted) { continue }
        "  $(Format-OverviewValue $item.id)  $($item.state)  owned=$(Format-OverviewValue $item.resources)  $(Format-OverviewValue $item.error)"
    }
    "Pending dispatches $($View.dispatcher.Pending)  |  Dropped logs $($View.droppedLogMessages)"
    'Highest P99 callbacks in current windows (ms)  |  50+ counts are session totals'
    foreach ($cost in $View.timings) {
        '  {0}/{1}  n={2}  p95={3:N3}  p99={4:N3}  peak={5:N3}  50+={6}' -f
            (Format-OverviewValue $cost.Owner),(Format-OverviewValue $cost.Operation),$cost.WindowSamples,
            $cost.P95Milliseconds,$cost.P99Milliseconds,$cost.WindowMaximumMilliseconds,$cost.SamplesAtLeast50Milliseconds
    }
}

# Read only the declared SDK range and requirements. The actual package
# loader remains responsible for admission, dependencies and conflicts.
function Get-PluginRequirements([string]$Path, $Snapshot) {
    $full=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $stream=[IO.File]::OpenRead($full)
    try {
        if ($stream.Length -gt 65536) { throw 'plugin.json exceeds 64 KiB.' }
        $options=[Text.Json.JsonDocumentOptions]::new()
        $options.MaxDepth=16
        $doc=[Text.Json.JsonDocument]::Parse($stream,$options)
    } finally { $stream.Dispose() }
    try {
        $fields=[Collections.Generic.Dictionary[string,Text.Json.JsonElement]]::new([StringComparer]::Ordinal)
        foreach ($field in $doc.RootElement.EnumerateObject()) {
            if (!$fields.TryAdd($field.Name,$field.Value)) { throw 'Duplicate manifest property.' }
        }
        $id=$fields['id'].GetString()
        if ($id -cnotmatch '^[a-z0-9][a-z0-9._-]{0,127}\z') { throw 'Missing or invalid plugin ID.' }
        $min=[version]::Parse($fields['minSdk'].GetString())
        $max=if ($fields.ContainsKey('maxSdkExclusive')) { [version]::Parse($fields['maxSdkExclusive'].GetString()) }
        if ($max -and $max -le $min) { throw 'Empty SDK range.' }
        $sdk=[version]::Parse($Snapshot.sdk)
        $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $known=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
        foreach ($row in $Snapshot.capabilities) { $known.Add($row.id,$row) }
        $groups=@{}
        foreach ($category in 'requiredCapabilities','optionalCapabilities') {
            $groups[$category]=@(
                if ($fields.ContainsKey($category)) {
                    foreach ($item in $fields[$category].EnumerateArray()) {
                        $key=$item.GetString()
                        if ([string]::IsNullOrWhiteSpace($key) -or !$seen.Add($key)) { throw 'Empty or repeated capability ID.' }
                        if ($known.ContainsKey($key)) { $known[$key] }
                        else {
                            [pscustomobject]@{id=$key; state='Missing'; provider=$null; verification=$null
                                operations=@(); reason=if ($Snapshot.kind -ceq 'RizToolbox.Sdk/2') {'Not declared by this SDK.'} else {'No provider in this snapshot.'}}
                        }
                    }
                }
            )
        }
        [pscustomobject][ordered]@{
            id=$id; sdk=$Snapshot.sdk; minSdk=$min.ToString()
            maxSdkExclusive=if ($max) { $max.ToString() }
            sdkInRange=($sdk -ge $min -and (!$max -or $sdk -lt $max))
            required=$groups.requiredCapabilities
            optional=$groups.optionalCapabilities
        }
    } finally { $doc.Dispose() }
}

# A compiler reference describes contracts only. It has no game, scene, provider
# or history and cannot be promoted to a live capability snapshot.
function Read-SdkGuide([string]$Directory) {
    $dir=(Resolve-Path -LiteralPath $Directory).Path
    $files=foreach ($file in 'sdk-manifest.json','sdk-contracts.json') {
        $item=Get-Item -LiteralPath (Join-Path $dir $file)
        if (!$item.Length -or $item.Length -gt 4MB) {throw "Invalid SDK document size for $file."}
        Get-Content -LiteralPath $item.FullName -Encoding utf8 -Raw | ConvertFrom-Json -Depth 12
    }
    $manifest,$guide=$files
    if ($manifest.schemaVersion -ne 1 -or $guide.schemaVersion -ne 2 -or
        $manifest.sdkContractVersion -cnotmatch '^\d+\.\d+\.\d+\z' -or
        $manifest.package -cne "RizToolbox.Sdk.$($manifest.sdkContractVersion).nupkg" -or
        $guide.target -cne 'steam-27110683' -or $guide.guideSha256 -cnotmatch '^[a-f0-9]{64}$' -or
        $guide.sdkVersion -cne $manifest.sdkContractVersion -or
        $guide.packageSha256 -cne $manifest.sha256 -or
        $manifest.sha256 -cne (Get-FileHash -LiteralPath (Join-Path $dir $manifest.package)).Hash.ToLowerInvariant() -or
        $guide.runtimeAvailabilityMustBeQueried -isnot [bool] -or !$guide.runtimeAvailabilityMustBeQueried) {
        throw 'SDK manifest, package and reference index do not match.'
    }
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if (!$guide.capabilities -or !$guide.publicInterfaces) {throw 'Empty SDK index.'}
    foreach ($row in $guide.capabilities) {
        if ($row.id -cnotmatch '^riz\.[a-z0-9._-]+\z' -or !$seen.Add($row.id) -or
            !$row.provider -or !$row.source -or !$row.scenes -or !$row.recovery -or $row.verification -cne 'Declared' -or
            !$row.usage -or !$row.limit -or $row.PSObject.Properties['state'] -or
            ($row.service -and $guide.publicInterfaces -cnotcontains $row.service) -or
            ((!$row.service) -ne ($row.id -ceq 'riz.practice'))) {throw "Invalid SDK row for $($row.id)."}
        $state=if ($row.service) {'Declared'} else {'Reserved'}
        $row | Add-Member -NotePropertyName state -NotePropertyValue $state
    }
    [pscustomobject][ordered]@{
        kind='RizToolbox.Sdk/2'; sdk=$guide.sdkVersion; packageSha256=$guide.packageSha256
        target=$guide.target;guideSha256=$guide.guideSha256
        runtimeAvailabilityMustBeQueried=$true; capabilities=$guide.capabilities; publicInterfaces=$guide.publicInterfaces
    }
}
if ($PSCmdlet.ParameterSetName -eq 'Sdk') {
    $report=Read-SdkGuide $SdkDirectory
    if ($PluginManifest) {
        $report | Add-Member -NotePropertyName plugin -NotePropertyValue (Get-PluginRequirements $PluginManifest $report)
    }
    if ($Json) { $report | ConvertTo-Json -Depth 12 } else { $report }
    return
}

$liveStatus=$null
$current=Read-CapabilitySnapshot $StatusPath ([ref]$liveStatus)
if ($Overview -and !$liveStatus) { throw 'Overview requires a live status.json snapshot, not capability history.' }
$requirements=if ($PluginManifest) { Get-PluginRequirements $PluginManifest $current }
$fingerprint=$current.build.Fingerprint
if ($fingerprint -cnotmatch '^[a-fA-F0-9]{64}$') { throw 'Expected a game build fingerprint.' }
if ($HistoryDirectory) {
    $dir=[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($HistoryDirectory))
    if (!$CompareTo) {
        $previous=Get-ChildItem -LiteralPath $dir.FullName -Filter 'capabilities-*.json' -File |
            Where-Object { $_.Name -match '^capabilities-[a-f0-9]{64}\.json$' -and $_.Name -ine "capabilities-$fingerprint.json" } |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        if ($previous) { $CompareTo=$previous.FullName }
    }
}
$changes=@()
$previousBuild=$null
if ($CompareTo) {
    $old=Read-CapabilitySnapshot $CompareTo
    $previousBuild=$old.build
    $a=@{}; $b=@{}
    foreach ($row in $old.capabilities) { $a.Add($row.id,$row) }
    foreach ($row in $current.capabilities) { $b.Add($row.id,$row) }
    $changes=@(foreach ($id in (@($a.Keys)+@($b.Keys) | Sort-Object -Unique)) {
        $why=@()
        if (!$a.ContainsKey($id)) { $why+='Added' }
        elseif (!$b.ContainsKey($id)) { $why+='Removed' }
        else {
            foreach ($name in 'version','provider','stability','scenes','operations','verification','state') {
                if ((ConvertTo-Json -InputObject $a[$id].$name -Depth 10 -Compress) -cne
                    (ConvertTo-Json -InputObject $b[$id].$name -Depth 10 -Compress)) { $why+=$name }
            }
        }
        if ($why.Count) {
            [pscustomobject]@{id=$id; changes=$why; before=if($a.ContainsKey($id)){$a[$id].state}; after=if($b.ContainsKey($id)){$b[$id].state}}
        }
    })
}
if ($HistoryDirectory) {
    $dest=Join-Path $dir.FullName "capabilities-$fingerprint.json"
    $temp="$dest.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllText($temp,($current | ConvertTo-Json -Depth 16))
        [IO.File]::Move($temp,$dest,$true)
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}
$report=[pscustomobject]@{snapshot=$current; comparedBuild=$previousBuild; changes=$changes}
if ($requirements) { $report | Add-Member -NotePropertyName plugin -NotePropertyValue $requirements }
if ($Overview) {
    $view=Get-HostOverview $liveStatus $current
    if (!$Json) {
        if ($requirements) {
            "Plugin  $($requirements.id)  SDK $($requirements.sdk)  in range=$($requirements.sdkInRange)"
            foreach ($row in $requirements.required) {
                "  $(Format-OverviewValue $row.id)  $(Format-OverviewValue $row.state)  $(Format-OverviewValue $row.reason)"
            }
            foreach ($row in $requirements.optional) {
                "  Optional  $(Format-OverviewValue $row.id)  $(Format-OverviewValue $row.state)  $(Format-OverviewValue $row.reason)"
            }
        }
        Show-HostOverview $view
        if ($previousBuild) { $changes | Format-Table id,changes,before,after -AutoSize | Out-String }
        return
    }
    $report | Add-Member -NotePropertyName overview -NotePropertyValue $view
}
if ($Json) { $report | ConvertTo-Json -Depth 20 } else { $report }
