# Embedded SDK sample and browser. Keep the original 16-file engine manifest
# independent. The installer adds these rows to its existing transaction only
# after a player explicitly requests the optional folder library.
function Get-RizLocalLibraryPaths {
    $chart = 'BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/tide-signal'
    @(
        'BepInEx/RizToolbox/mods/sample.local-library/LocalLibrary.dll'
        'BepInEx/RizToolbox/mods/sample.local-library/plugin.json'
        'BepInEx/RizToolbox/mods/tools.local-catalog/RizToolbox.Examples.dll'
        'BepInEx/RizToolbox/mods/tools.local-catalog/plugin.json'
        "$chart/song.json"
        "$chart/chart.json"
        "$chart/song.wav"
        "$chart/cover.png"
    )
}

function Get-RizLocalLibraryPayload([string]$Root, $ReceiptFiles) {
    $folder = Assert-EngineOrdinaryPath $Root -Directory
    $required = @(Get-RizLocalLibraryPaths)
    Assert-EnginePackageTree $folder $required
    $verified = if ($PSBoundParameters.ContainsKey('ReceiptFiles')) {
        Assert-EngineFileRows $ReceiptFiles $required $folder
    }
    $items = foreach ($relative in $required) {
        $source = Get-EnginePackageFile $folder $relative
        $hash = if ($verified) { $verified[$relative] } else { Get-EnginePackageHash $source }
        [pscustomobject]@{ source = $source; path = $relative; sha256 = $hash }
    }
    foreach ($spec in @(
        @{ id = 'sample.local-library'; assembly = 'LocalLibrary.dll'; type = 'LocalLibrary.Plugin'; version = '0.1.0' },
        @{ id = 'tools.local-catalog'; assembly = 'RizToolbox.Examples.dll'; type = 'RizToolbox.Examples.LocalCatalogBrowserPlugin'; version = '0.4.0' }
    )) {
        $plugin = Read-EnginePackageJson (Get-EnginePackageFile $folder "BepInEx/RizToolbox/mods/$($spec.id)/plugin.json")
        Assert-EnginePackage ($plugin.id -ceq $spec.id -and $plugin.version -ceq $spec.version -and
            $plugin.entryAssembly -ceq $spec.assembly -and $plugin.entryType -ceq $spec.type -and
            $plugin.minSdk -ceq '1.8.0' -and $plugin.maxSdkExclusive -ceq '2.0.0') "unexpected LOCAL plugin metadata for $($spec.id)."
    }
    $song = Read-EnginePackageJson ($items | Where-Object path -clike '*/song.json').source
    Assert-EnginePackage ($song.title -ceq 'Tide Signal' -and $song.charts.Count -eq 1 -and
        $song.charts[0].file -ceq 'chart.json' -and $song.charts[0].id -ceq 'easy') 'unexpected LOCAL example song.'
    return $items
}

function New-RizLocalLibraryReceipt([object[]]$Items, [string]$CandidateHash) {
    [ordered]@{
        schemaVersion = 1
        steamBuild = 27110683
        candidateManifestSha256 = $CandidateHash
        files = @($Items | ForEach-Object { [ordered]@{ path = $_.path; sha256 = $_.sha256 } })
    }
}

function Get-RizLocalLibraryPlan([string]$Root, [string]$CandidateHash, [string]$Game, [hashtable]$Owned) {
    $proof = Read-EnginePackageJson (Get-EnginePackageFile $Root 'local-library.json')
    Assert-EnginePackage ($proof.schemaVersion -eq 1 -and $proof.steamBuild -eq 27110683 -and
        $proof.candidateManifestSha256 -is [string] -and $proof.candidateManifestSha256 -ceq $CandidateHash) 'LOCAL library belongs to another package.'
    $items = @(Get-RizLocalLibraryPayload (Join-Path $Root 'local-library') -ReceiptFiles $proof.files)
    $pending = [Collections.Generic.List[object]]::new()
    foreach ($row in $items) {
        $relative = $row.path.Replace('/','\')
        $target = Get-InstallTarget $Game $relative
        if (!$Owned.ContainsKey($relative) -and (Test-Path -LiteralPath $target)) {
            # Preserve an identical manual installation without claiming it
            # on uninstall. Never mix different revisions or overwrite edits.
            if (!(Test-Path -LiteralPath $target -PathType Leaf) -or (Get-InstallHash $target) -cne $row.sha256) {
                throw "Existing LOCAL file differs. Back it up before changing versions: $relative"
            }
            continue
        }
        $pending.Add([pscustomobject]@{source=$row.source; path=$relative; sha256=$row.sha256})
    }
    Assert-InstallPlan $Game $pending $Owned
    return [pscustomobject]@{ Files=$items.Count; Plan=$pending.ToArray(); Preserved=$items.Count-$pending.Count }
}
