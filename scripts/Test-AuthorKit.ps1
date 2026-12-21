#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ArchivePath, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'PlayerCreator.Common.ps1')
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Select a fresh kit test directory.' }
$kit=Join-Path $out 'isolated kit'
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $ArchivePath).Path, $kit)
$sdkFiles=@("$kit/tools/creator/RizToolbox.Sdk.dll", "$kit/tools/observer-host/RizToolbox.Sdk.dll")
if ((Get-FileHash -LiteralPath $sdkFiles[0]).Hash -cne (Get-FileHash -LiteralPath $sdkFiles[1]).Hash) {
    throw 'Creator CLI and offline host do not have the same SDK. Rebuild both before testing author projects.'
}
if (Test-Path -LiteralPath "$kit/tools/observer-host/profiles") { throw 'Offline preview must not bundle game profiles.' }
& "$PSScriptRoot/diagnostics/Test-SampleResult.ps1" -ReportPath "$kit/Get-RizRunReport.ps1"
& "$PSScriptRoot/diagnostics/Test-LocalSongPack.ps1" -KitDirectory $kit -OutputDirectory (Join-Path $out 'song pack regression')
& "$PSScriptRoot/diagnostics/Test-CreatorCommands.ps1" -KitDirectory $kit -OutputDirectory (Join-Path $out 'creator projects')
# The runtime always uses its own approved code. Check the examples separately with
# the same public SDK and a caller-supplied, pinned be.789 directory.
$advanced="$kit/advanced/be789"
if (@(Get-ChildItem -LiteralPath $advanced -Recurse -Filter '*.dll').Count -ne 1 -or
    !(Test-Path -LiteralPath "$advanced/ref/RizToolbox.Compatibility.BepInEx.dll")) { throw 'Unexpected observer kit binaries.' }
$bepCore=(Resolve-Path -LiteralPath "$PSScriptRoot/../.tools/bepinex-789/BepInEx/core").Path
foreach ($id in 'Summary','Sessions') {
    & dotnet build "$advanced/$id/$id.csproj" -c Release -m:1 --nologo -v:q "-p:BepCore=$bepCore" "-p:RestorePackagesPath=$out/observer-nuget" | Out-Host
    if ($LASTEXITCODE) {throw "Observer kit sample failed $id"}
}
foreach ($id in 'Settings','Summary','Sessions') {
    if (!(Test-Path -LiteralPath "$advanced/$id/bin/Release/net6.0/RizToolbox.Be789.$id.dll")) { throw "Missing observer $id." }
}
Write-Output 'PASS external kit builds three be.789 BasePlugin projects'
& "$PSScriptRoot/diagnostics/Test-CreatorObservers.ps1" -KitDirectory $kit -OutputDirectory (Join-Path $out 'observer projects') -BepDirectory (Split-Path -Parent $bepCore)
$game=Join-Path $out 'test game'
$null=[IO.Directory]::CreateDirectory("$game/BepInEx/plugins/RizToolbox")
[IO.File]::WriteAllText("$game/BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll", 'fixture')
function Check-Archive($Mod, [string]$Name) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Mod.Archive)
    try {
        $files=@($zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
        if ($files -cnotcontains "$($Mod.PluginId)/$Name.dll" -or $files -cnotcontains "$($Mod.PluginId)/plugin.json" -or
            @($files | Where-Object { $_ -match 'RizToolbox\..*\.dll$|\.pdb$|\.cs$' }).Count) { throw "Wrong mod payload for $Name." }
    } finally { $zip.Dispose() }
    Write-Output "PASS $($Mod.PluginId) independent SDK archive"
}
$make=Join-Path $kit 'New-RizMod.ps1'
# Only the bundled, trusted samples share the test's private restore directory.
# Every project still restores its own dependencies and verifies the SDK archive.
$sampleRestore=Join-Path $out 'sample-restore'
$reader=Join-Path $kit 'Get-RizCapabilities.ps1'
$guide=& $reader -SdkDirectory "$kit/sdk"
$examples=@($guide.capabilities | Where-Object state -ceq 'Declared')
$api=Get-Content -LiteralPath "$kit/sdk/API.md" -Raw -Encoding utf8
if ($guide.sdk -cne '1.8.0' -or !$guide.runtimeAvailabilityMustBeQueried -or
    $examples.id -cnotcontains 'riz.window.background-play' -or $examples.Count -ne ($guide.capabilities.Count-1) -or
    @($examples | Where-Object { !$_.example -or !$api.Contains($_.example) -or !$_.modExample -or !$api.Contains($_.modExample) }).Count) { throw 'Incomplete SDK reference.' }
$probe="$out/reference-probe.json"
@{id='demo.reference';minSdk='2.0.0';requiredCapabilities=@('riz.practice','riz.unknown','riz.window.background-play')} |
    ConvertTo-Json | Set-Content -LiteralPath $probe
$view=(& $reader -SdkDirectory "$kit/sdk" -PluginManifest $probe -Json | ConvertFrom-Json).plugin
if ($view.sdkInRange -or ($view.required.state -join ',') -cne 'Reserved,Missing,Declared') {throw 'SDK reported a false runtime state.'}
try { & $reader -SdkDirectory "$kit/sdk" -Overview; throw 'Mixed SDK and runtime states.' }
catch [Management.Automation.ParameterBindingException] {}
$bad="$out/wrong sdk"
Copy-Item -LiteralPath "$kit/sdk" -Destination $bad -Recurse
Add-Content -LiteralPath "$bad/RizToolbox.Sdk.1.8.0.nupkg" -Value 'changed'
try { & $reader -SdkDirectory $bad; throw 'Accepted a different SDK.' }
catch { if ($_.Exception.Message -notlike 'SDK manifest, package*') { throw } }
Write-Output "PASS SDK reference ($($guide.capabilities.Count) capabilities, $($guide.publicInterfaces.Count) interfaces), manifest and package checks"
$plugin=& $make -Project "$out/StarChart" -Id demo.star-chart -GameDirectory $game
Check-Archive $plugin StarChart
if (!(Test-Path -LiteralPath "$game/BepInEx/RizToolbox/mods/demo.star-chart/StarChart.dll")) { throw 'Mod deployment failed.' }
# Compile every published lookup, including the introductory code block, in
# the second build of the external template. No lookup is executed.
$snippet=[regex]::Match($api,'(?s)~~~csharp\r?\n(.*?)\r?\n~~~')
if (!$snippet.Success) {throw 'Missing SDK introductory example.'}
@(
    'using RizToolbox.Sdk;'
    'static class GuideExamples { public static void Check(IPluginContext context) {'
    $snippet.Groups[1].Value
    'var ctx = new ModContext(context);'
    foreach ($entry in $examples) { '_ = '+$entry.example+';'; '_ = '+$entry.modExample+';' }
    '} }'
) | Set-Content -LiteralPath "$out/StarChart/GuideExamples.cs" -Encoding utf8
try { & $make -Project "$out/StarChart" -GameDirectory $game; throw 'Overwrote an installed mod.' }
catch { if ($_.Exception.Message -notlike 'Mod already exists*') { throw } }
$song=& $make -Project "$out/SeaGlass" -Id demo.sea-glass -Template riz-song
Check-Archive $song SeaGlass
# Exercise the shipped report without a host, DLL loading or game files.
$history="$out/isolated-capabilities.json"
@{kind='RizToolbox.Capabilities/1';build=@{Fingerprint=('a'*64)};sdk='1.8.0'
  capabilities=@(@{id='fixture.only';state='Dormant'})} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $history
$sampleOut=Join-Path $out 'sample-packages'
$null=New-Item -ItemType Directory -Path $sampleOut
$names='TimingReport','LiveInfo','JudgementAnalysis','HookMonitor','PlayKeys','SongBrowser','SongScores','ModManager','Theme','Practice','DeveloperPanel','BackgroundPlay','LocalLibrary'
if (Compare-Object $names @(Get-ChildItem "$kit/samples" -Directory -Name) -CaseSensitive) {throw 'Unexpected sample projects.'}
foreach ($name in $names) {
    $path="$kit/samples/$name/plugin.json"
    $manifest=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $offline=(& $reader -SdkDirectory "$kit/sdk" -PluginManifest $path).plugin
    if (!$offline.sdkInRange -or $offline.id -cne $manifest.id -or
        ($offline.required.id -join ',') -cne ($manifest.requiredCapabilities -join ',') -or
        @($offline.required | Where-Object state -cne 'Declared').Count) {throw "Undeclared SDK requirement in $name."}
    $view=(& $reader -StatusPath $history -PluginManifest $path).plugin
    if (!$view.sdkInRange -or $view.id -cne $manifest.id -or !$view.required.Count -or
        ($view.required.id -join ',') -cne ($manifest.requiredCapabilities -join ',') -or
        @($view.required | Where-Object state -cne 'Missing').Count) {throw "Incorrect offline capability report for $name."}
    if ($name -ceq 'JudgementAnalysis' -and (($offline.optional.id -join ',') -cne 'riz.runs,riz.ui.windows,riz.mods.installed,riz.scenes' -or
        @($offline.optional | Where-Object state -cne 'Declared').Count)) { throw 'Missing optional result requirements.' }
    $plugin=& $make -Project "$kit/samples/$name" -RestoreDirectory $sampleRestore
    if ($name -ceq 'ModManager') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'manager-package'))
    }
    if ($name -ceq 'DeveloperPanel') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'developer-package'))
    }
    if ($name -ceq 'PlayKeys') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'play-keys-package'))
    }
    if ($name -ceq 'Practice') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'practice-package'))
    }
    if ($name -ceq 'LiveInfo') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'hud-package'))
    }
    if ($name -ceq 'SongScores') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'score-package'))
    }
    if ($name -cin 'TimingReport','JudgementAnalysis') {
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'result-packages'))
    }
    Check-Archive $plugin $name
    [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive,(Join-Path $out 'creator-samples'))
    Copy-Item -LiteralPath $plugin.Archive -Destination $sampleOut
    if ($name -ceq 'LocalLibrary') {
        $demoRoot=Join-Path $out 'local-library-demo'
        $data=Join-Path $demoRoot 'BepInEx/RizToolbox'
        $mods=Join-Path $data 'mods'
        $songs=Join-Path $data 'plugin-storage/storage/plugin-sample.local-library/data/Charts'
        $null=New-Item -ItemType Directory -Path $mods,$songs
        [IO.Compression.ZipFile]::ExtractToDirectory($plugin.Archive, $mods)
        Copy-Item -LiteralPath "$kit/tools/tools.local-catalog" -Destination $mods -Recurse
        Copy-Item -LiteralPath "$kit/samples/LocalLibrary/Charts/tide-signal" -Destination $songs -Recurse
        $song=Get-Content -LiteralPath "$songs/tide-signal/song.json" -Raw | ConvertFrom-Json
        if ($song.title -cne 'Tide Signal' -or $song.charts.Count -ne 1 -or $song.charts[0].file -cne 'chart.json') {
            throw 'Missing LOCAL folder manifest or unexpected demo chart.'
        }
        foreach ($asset in 'song.wav','cover.png','chart.json') {
            if ((Get-FileHash "$songs/tide-signal/$asset").Hash -cne (Get-FileHash "$kit/templates/riz-song/assets/$asset").Hash) {
                throw "LOCAL demo asset differs from the template: $asset"
            }
        }
        $folderZip=Join-Path $out 'RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip'
        [IO.Compression.ZipFile]::CreateFromDirectory($demoRoot,$folderZip)
        $zip=[IO.Compression.ZipFile]::OpenRead($folderZip)
        try {
            $chartRoot='plugin-storage/storage/plugin-sample.local-library/data/Charts/tide-signal'
            $expected=@('mods/sample.local-library/LocalLibrary.dll','mods/sample.local-library/plugin.json',
                'mods/tools.local-catalog/RizToolbox.Examples.dll','mods/tools.local-catalog/plugin.json',
                "$chartRoot/song.json","$chartRoot/song.wav","$chartRoot/chart.json","$chartRoot/cover.png")
            $actual=@($zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
            if (Compare-Object @($expected | ForEach-Object { "BepInEx/RizToolbox/$_" }) $actual -CaseSensitive) {
                throw 'Unexpected files in LOCAL folders demo.'
            }
        } finally { $zip.Dispose() }
        Write-Output 'PASS standalone LOCAL folders demo with browser and original template assets'
        & "$PSScriptRoot/diagnostics/Test-LocalLibraryInstall.ps1" -DemoDirectory $demoRoot -OutputDirectory (Join-Path $out 'library installation regression')
    }
}
if (@(Get-ChildItem -LiteralPath $sampleOut -File -Filter '*.zip').Count -ne $names.Count) {throw 'Missing standalone mod archives.'}
if (@(Get-ChildItem -LiteralPath (Join-Path $out 'creator-samples') -Directory).Count -ne $names.Count) {
    throw 'Missing Creator sample directories.'
}
if (@(Get-ChildItem -LiteralPath $sampleRestore -Directory -Filter 'riz-feed-*').Count -ne 1 -or
    @(Get-ChildItem "$kit/samples/*/obj/riz-feed-*" -Directory).Count) {
    throw 'The bundled examples must share one isolated SDK restore.'
}
Get-CreatorSamplesBuild $kit $sampleOut | ConvertTo-Json -Depth 4 -Compress |
    Set-Content -LiteralPath "$sampleOut/player-samples.json" -Encoding utf8
