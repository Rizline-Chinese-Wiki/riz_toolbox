#requires -Version 7.2
. (Join-Path $PSScriptRoot 'PackageDistribution.Common.ps1')

# The internal Author package already carries the ordinary runtime. Retain its
# verified hashes in Creator, without redistributing a second game runtime.
function Get-PlayerCreatorBuild([string]$Kit, $Distribution) {
    $build = Get-RuntimeDistributionSteamBuildId $Distribution
    $sdk = Get-DistributionSdkPackage "$Kit/sdk"
    $runtime = [ordered]@{}
    foreach ($path in Get-RuntimeDistributionPaths -SteamBuildId $build) {
        $row = @($Distribution.files | Where-Object path -CEQ $path)
        if ($row.Count -ne 1) { throw "Missing shared Player component: $path" }
        $runtime[$path] = $row[0].sha256
    }
    $tools = [ordered]@{}
    foreach ($path in 'creator/riz.dll','creator/RizToolbox.Installation.dll','creator/RizToolbox.Community.dll',
        'observer-host/RizToolbox.Creator.ObserverHost.dll','song-pack/RizToolbox.SongPack.dll',
        'observer-host/RizToolbox.Be789.Settings.dll','observer-host/RizToolbox.Be789.Sessions.dll',
        'observer-host/RizToolbox.Be789.Summary.dll',
        'tools.local-catalog/plugin.json','tools.local-catalog/RizToolbox.Examples.dll') {
        Assert-DistributionPathWithoutLinks "$Kit/tools/$path"
        $tools[$path] = Get-DistributionHash "$Kit/tools/$path"
    }
    foreach ($tool in 'creator','observer-host') {
        $shared = @('Sdk','Core','Hosting')
        if ($tool -eq 'observer-host') { $shared += 'Runtime','Adapter' }
        foreach ($name in $shared) {
            $path = "$Kit/tools/$tool/RizToolbox.$name.dll"
            Assert-DistributionPathWithoutLinks $path
            if ((Get-DistributionHash $path) -cne $runtime["BepInEx/plugins/RizToolbox/RizToolbox.$name.dll"]) {
                throw "Creator $tool and Player must use the same RizToolbox.$name.dll."
            }
        }
    }
    # A change to a sample alone need not change any host DLL. Pair the source
    # projects too so a stale ZIP cannot follow an otherwise unchanged runtime.
    $inputs = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($file in Get-ChildItem -LiteralPath "$Kit/samples" -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath($Kit, $file.FullName).Replace('\','/')
        if ($relative -match '/(bin|obj)/') { continue }
        Assert-DistributionPathWithoutLinks $file.FullName
        $inputs.Add($relative,(Get-DistributionHash $file.FullName))
    }
    [ordered]@{
        schemaVersion=1; version=$Distribution.version; targetSteamBuildId=$build
        sdkVersion=$sdk.Version; packageSha256=$sdk.Sha256; referenceSha256=$sdk.ReferenceSha256
        runtime=$runtime; tools=$tools; samples=$inputs
    }
}

function Get-CreatorSamplesBuild([string]$Kit, [string]$Samples) {
    $stamp = "$Kit/sdk/player-build.json"
    Assert-DistributionPathWithoutLinks $stamp
    $archives = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($file in Get-ChildItem -LiteralPath $Samples -File -Filter '*.zip') {
        Assert-DistributionPathWithoutLinks $file.FullName
        $archives.Add($file.Name, (Get-DistributionHash $file.FullName))
    }
    [ordered]@{ schemaVersion=1; buildSha256=(Get-DistributionHash $stamp); archives=$archives }
}

function Assert-PlayerCreatorBuild([string]$Kit, $Distribution, [string]$Samples) {
    $stamp = "$Kit/sdk/player-build.json"
    Assert-DistributionPathWithoutLinks $stamp
    $expected = Get-PlayerCreatorBuild $Kit $Distribution
    $actual = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json -AsHashtable
    foreach ($key in 'schemaVersion','version','targetSteamBuildId','sdkVersion','packageSha256','referenceSha256') {
        if ($expected[$key] -cne $actual[$key]) { throw "Player and Creator builds differ: $key" }
    }
    foreach ($group in 'runtime','tools','samples') {
        if ($actual[$group].Count -ne $expected[$group].Count) { throw "Player and Creator file counts differ: $group" }
        foreach ($path in $expected[$group].Keys) {
            if ($actual[$group][$path] -cne $expected[$group][$path]) { throw "Player and Creator builds differ: $path" }
        }
    }
    $receipt = "$Samples/player-samples.json"
    Assert-DistributionPathWithoutLinks $receipt
    $samplesBuild = Get-CreatorSamplesBuild $Kit $Samples
    $tested = Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json -AsHashtable
    if ($tested.schemaVersion -ne 1 -or $tested.buildSha256 -cne $samplesBuild.buildSha256 -or
        $tested.archives.Count -ne $samplesBuild.archives.Count) {
        throw 'Sample ZIPs do not match this Creator build. Run Test-AuthorKit again.'
    }
    foreach ($entry in $samplesBuild.archives.GetEnumerator()) {
        if ($tested.archives[$entry.Key] -cne $entry.Value) { throw "Changed Creator sample: $($entry.Key)" }
    }
}
