#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Game')]
param(
    [Parameter(Mandatory,ParameterSetName='Game')][string]$GameDirectory,
    [Parameter(Mandatory,ParameterSetName='File')][string]$StatusPath,
    [string]$CompareTo,
    [string]$HistoryDirectory,
    [switch]$Json
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if ($PSCmdlet.ParameterSetName -eq 'Game') {
    $StatusPath=Join-Path $GameDirectory 'BepInEx/RizToolbox/status.json'
}
function Read-CapabilitySnapshot([string]$Path) {
    $file=Get-Item -LiteralPath $Path
    if ($file.PSIsContainer -or $file.Length -gt 32MB) { throw 'Expected one bounded host snapshot.' }
    $document=Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8 | ConvertFrom-Json -Depth 50
    if ($document.PSObject.Properties['snapshot']) { $document=$document.snapshot }
    if ($document.PSObject.Properties['kind'] -and $document.kind -ceq 'RizToolbox.Capabilities/1') {
        if (!$document.capabilities -or $document.build.Fingerprint -cnotmatch '^[a-fA-F0-9]{64}$' -or
            @($document.capabilities.id | Sort-Object -Unique).Count -ne @($document.capabilities).Count) {
            throw 'Invalid capability snapshot.'
        }
        return $document
    }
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
$current=Read-CapabilitySnapshot $StatusPath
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
if ($Json) { $report | ConvertTo-Json -Depth 20 } else { $report }
