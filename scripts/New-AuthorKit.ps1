#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DistributionDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'PlayerCreator.Common.ps1')
$repo=Split-Path -Parent $PSScriptRoot
$root=(Resolve-Path -LiteralPath $DistributionDirectory).Path
$manifest=Get-Content -LiteralPath "$root/package-manifest.json" -Raw | ConvertFrom-Json -AsHashtable
Assert-RuntimeDistribution "$root/package" $manifest 'Author'
if ($manifest.targetSteamBuildId -ne 27110683 -or $manifest.version -cne '0.4.0') { throw 'Wrong author distribution.' }
$dest=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $dest) {throw 'Select a new output directory.'}
$kit=Join-Path $dest 'kit'
$null=[IO.Directory]::CreateDirectory($dest)
Copy-Item -LiteralPath "$root/package/author" -Destination $kit -Recurse
foreach ($file in 'README.md','NuGet.Config','New-RizMod.ps1','New-RizSong.ps1') {
    Copy-Item -LiteralPath "$repo/templates/author-kit/$file" -Destination $kit
}
Copy-Item -LiteralPath "$repo/LICENSE","$PSScriptRoot/Send-HostCommand.ps1","$PSScriptRoot/Get-RizCapabilities.ps1" -Destination $kit
Copy-Item -LiteralPath "$PSScriptRoot/Get-RizRunReport.ps1" -Destination $kit
$null=New-Item -ItemType Directory -Path "$kit/diagnostics"
Copy-Item -LiteralPath "$PSScriptRoot/diagnostics/Measure-SampleResult.ps1","$PSScriptRoot/diagnostics/Measure-Judgement.ps1" -Destination "$kit/diagnostics"
# Package the production plugin sources, not a fork of the examples.
$shared=@('PluginRuntime.cs','Settings.cs')
$basicSources=@{
    SongBrowser=$shared+@('SongScoresPlugin.cs','SongScoresPlugin.Browser.cs')
    Theme=$shared+@('ThemePlugin.cs','ThemeContent.cs','ThemePlugin.Library.cs')
}
foreach ($sample in Get-ChildItem -LiteralPath "$repo/templates/author-kit/samples" -Directory) {
    $path=Join-Path $kit "samples/$($sample.Name)"
    $null=[IO.Directory]::CreateDirectory($path)
    foreach ($file in 'Plugin.cs','plugin.json',"$($sample.Name).csproj") {
        Copy-Item -LiteralPath (Join-Path $sample.FullName $file) -Destination $path
    }
    foreach ($source in $basicSources[$sample.Name]) {
        Copy-Item -LiteralPath "$repo/examples/RizToolbox.BasicPlugins/$source" -Destination $path
    }
}
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/LocalLibrary/SongManifest.cs" -Destination "$kit/samples/LocalLibrary"
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/DeveloperPanel/ModPage.cs" -Destination "$kit/samples/DeveloperPanel"
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/DeveloperPanel/DependencyPage.cs" -Destination "$kit/samples/DeveloperPanel"
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/DeveloperPanel/ModificationPage.cs" -Destination "$kit/samples/DeveloperPanel"
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/DeveloperPanel/HierarchyPage.cs" -Destination "$kit/samples/DeveloperPanel"
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/DeveloperPanel/PanelNavigation.cs" -Destination "$kit/samples/DeveloperPanel"
# Ship source plus a reference assembly. The optional vendor dependencies are local inputs.
$advanced=Join-Path $kit 'advanced/be789'
$null=[IO.Directory]::CreateDirectory("$advanced/ref")
Copy-Item -LiteralPath "$repo/templates/author-kit/advanced/be789/Directory.Build.props" -Destination $advanced
$bridge="$repo/src/RizToolbox.Compatibility.BepInEx"
& dotnet build "$bridge/RizToolbox.Compatibility.BepInEx.csproj" --configuration Release --nologo -v:q | Out-Host
if ($LASTEXITCODE) {throw 'BepInEx observer reference build failed.'}
Copy-Item -LiteralPath "$bridge/obj/Release/net6.0/ref/RizToolbox.Compatibility.BepInEx.dll" -Destination "$advanced/ref"
foreach ($id in 'Settings','Sessions','Summary') {
    $null=[IO.Directory]::CreateDirectory("$advanced/$id")
    foreach ($file in 'Plugin.cs',"$id.csproj") {
        Copy-Item -LiteralPath "$repo/src/RizToolbox.Compatibility.Samples/$id/$file" -Destination "$advanced/$id"
    }
}
# Creator's separate managed test process; be.789 binaries come from the author at run time.
$observerHost=Join-Path $kit 'tools/observer-host'
& dotnet publish "$repo/tools/RizToolbox.ObserverHost/RizToolbox.ObserverHost.csproj" -c Release --no-self-contained -m:2 -o $observerHost -p:DebugType=None -p:GenerateDocumentationFile=false --nologo | Out-Host
if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$observerHost/RizToolbox.Creator.ObserverHost.dll")) {throw 'Creator observer host failed to publish.'}
if (@(Get-ChildItem -LiteralPath $observerHost -File | Where-Object { $_.Name -cnotlike 'RizToolbox.*' }).Count) {throw 'Unexpected vendor files in observer host.'}
foreach ($template in 'Observer', 'NativeScore') {
    Copy-Item -LiteralPath "$repo/templates/author-kit/advanced/be789/$template" -Destination $advanced -Recurse
}
# Publish only the offline CPU checker, with no host or private game libraries.
$packer=Join-Path $kit 'tools/song-pack'
& dotnet publish "$repo/tools/RizToolbox.SongPack/RizToolbox.SongPack.csproj" --configuration Release --no-self-contained --output "$packer" --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'The offline song packer failed to build.' }
$payload=@('RizToolbox.SongPack.dll','RizToolbox.SongPack.deps.json','RizToolbox.SongPack.runtimeconfig.json')
if (Compare-Object $payload @(Get-ChildItem -LiteralPath $packer -Force | ForEach-Object Name) -CaseSensitive) {
    throw 'Unexpected offline song tool payload.'
}
# A ready-to-copy song folder. Share the same original assets as riz-song.
$demo=Join-Path $kit 'samples/LocalLibrary/Charts/tide-signal'
$null=New-Item -ItemType Directory -Path $demo
Copy-Item -LiteralPath "$repo/templates/author-kit/samples/LocalLibrary/song.json" -Destination $demo
foreach ($asset in 'cover.png','chart.json','song.wav') {
    Copy-Item -LiteralPath "$repo/templates/riz-song/assets/$asset" -Destination $demo
}
$sdk=Get-Content -LiteralPath "$kit/sdk/sdk-manifest.json" -Raw | ConvertFrom-Json -AsHashtable
if ($sdk.sdkContractVersion -cne '1.8.0' -or (Get-DistributionHash "$kit/sdk/$($sdk.package)") -cne $sdk.sha256) { throw 'SDK mismatch.' }
& "$PSScriptRoot/Export-SdkContracts.ps1" -SdkDirectory "$kit/sdk"
& dotnet publish "$repo/tools/RizToolbox.Creator/RizToolbox.Creator.csproj" -c Release --no-self-contained -o "$kit/tools/creator" --nologo | Out-Host
if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$kit/tools/creator/riz.dll")) {throw 'Creator CLI build failed.'}
Copy-Item -LiteralPath "$repo/templates/author-kit/riz.cmd","$repo/templates/author-kit/Reload-RizMod.ps1" -Destination $kit
$build = Get-PlayerCreatorBuild $kit $manifest
# The ref-only NuGet assembly is a different PE from the implementation used by the host.
if ($build.referenceSha256 -cne (Get-DistributionHash "$repo/src/RizToolbox.Sdk/obj/Release/net6.0/ref/RizToolbox.Sdk.dll")) {
    throw 'The Creator SDK package contains a different compiler reference. Rebuild the Author distribution.'
}
$build | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$kit/sdk/player-build.json" -Encoding utf8
$zip=Join-Path $dest 'RizToolbox-Creator-1.8.0-Steam27110683.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($kit, $zip)
[pscustomobject]@{ArchivePath=$zip; SHA256=Get-DistributionHash $zip; Kit=$kit}
