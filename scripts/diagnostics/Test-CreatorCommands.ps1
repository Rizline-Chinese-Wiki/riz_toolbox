#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Select a new Creator test directory.' }
$null=[IO.Directory]::CreateDirectory($out)
$cli=Join-Path $kit 'tools/creator/riz.dll'
$clock=Join-Path $out 'TimingDemo'
$song=Join-Path $out 'my-song'
function Invoke-Creator([string[]]$Options,[switch]$Reject,[string]$ExpectedError) {
    $PSNativeCommandUseErrorActionPreference=$false
    $log=@(& dotnet $cli @Options 2>&1)
    if (($LASTEXITCODE -eq 0) -eq [bool]$Reject) {
        throw "Unexpected Creator exit $LASTEXITCODE for $Options. $($log -join ' ')"
    }
    if ($ExpectedError -and !($log -join ' ').Contains($ExpectedError)) {
        throw "Expected '$ExpectedError' for $Options. $($log -join ' ')"
    }
    if (!$Reject) { $log | Out-Host }
}
$prior=$env:RIZ_GAME
try {
    $env:RIZ_GAME=$null
    Invoke-Creator @('doctor')
    $info=@(& dotnet $cli doctor --capability riz.gameplay.controls) -join ' '
    if ($LASTEXITCODE -or $info -notmatch 'ctx\.Gameplay' -or $info -notmatch 'Conditional' -or
        $info -notmatch 'rizline\.gameplay-primitives') { throw 'Missing Creator capability information.' }
    Invoke-Creator @('doctor','--capability','riz.practice')
    Invoke-Creator @('doctor','--capability','riz.unknown') -Reject
    Invoke-Creator @('doctor','--capability','riz.hooks.observe','--game',$out) -Reject
    foreach ($template in 'timing','mod','hud') {
        Invoke-Creator @('new',$clock,'--template',$template,'--id','example.timing') -Reject -ExpectedError 'studio.timing'
        if (Test-Path -LiteralPath $clock) { throw 'Invalid ID created a project.' }
    }
    Invoke-Creator @('new',$clock,'--template','timing','--id','studio.timing') -ExpectedError '.\riz.cmd check'
    Invoke-Creator @('new',$clock,'--template','mod') -Reject
    Invoke-Creator @('check',$clock)
    $src=Get-Content "$clock/Plugin.cs" -Raw
    # The first C# example in the shipped guide should be the project just generated.
    $readme=[IO.File]::ReadAllText("$kit/README.md")
    $first=[regex]::Match($readme, '(?ms)^```csharp\r?\n(.+?)^```')
    if (!$first.Success -or $first.Groups[1].Value.Trim().ReplaceLineEndings() -cne $src.Trim().ReplaceLineEndings()) {
        throw 'The Creator README and the TimingDemo template have diverged.'
    }
    foreach ($link in [regex]::Matches($readme, '\]\((guides/[A-Za-z]+\.md)[#)]')) {
        if (!(Test-Path -LiteralPath (Join-Path $kit $link.Groups[1].Value) -PathType Leaf)) {
            throw "Missing Creator guide $($link.Groups[1].Value)."
        }
    }
    if (!$src.Contains('namespace TimingDemo;') -or !$src.Contains(': RizMod') -or $src.Contains('studio.timing')) {throw 'Incorrect template.'}
    try {
        # The compiler accepts this namespace, but the manifest still names TimingDemo.Plugin.
        [IO.File]::WriteAllText("$clock/Plugin.cs",$src.Replace('namespace TimingDemo;', 'namespace timingDemo;'))
        $missing="Missing entry type 'TimingDemo.Plugin'"
        Invoke-Creator @('build',$clock) -Reject -ExpectedError $missing
        Invoke-Creator @('pack',$clock,'--output',"$out/packs") -Reject -ExpectedError $missing
        # A legal C# class can still be impossible for the Player to instantiate.
        foreach ($invalid in @(
            @('namespace TimingDemo; public struct Plugin { public Plugin() { } }', 'is a value type'),
            @('namespace TimingDemo; public sealed class Plugin { }', 'must derive from RizMod or implement IRizPlugin'),
            @($src.Replace('public sealed class Plugin','internal sealed class Plugin'), 'public, non-abstract class'),
            @($src.Replace('public sealed class Plugin','public abstract class Plugin'), 'public, non-abstract class'),
            @($src.Replace('public override void OnEnable','private Plugin() { } public override void OnEnable'), 'public parameterless constructor'),
            @($src.Replace('public override void OnEnable','public Plugin(int value) { } public override void OnEnable'), 'public parameterless constructor'))) {
            [IO.File]::WriteAllText("$clock/Plugin.cs",$invalid[0])
            Invoke-Creator @('pack',$clock,'--output',"$out/packs") -Reject -ExpectedError $invalid[1]
        }
        if ((Test-Path -LiteralPath "$out/packs") -and (Get-ChildItem -LiteralPath "$out/packs" -Force)) {
            throw 'A rejected entry type left a package behind.'
        }
    } finally { [IO.File]::WriteAllText("$clock/Plugin.cs",$src) }
    Invoke-Creator @('build',$clock)
    if (Test-Path "$clock/bin/packages") {throw 'build must not pack.'}
    Invoke-Creator @('pack',$clock,'--output',"$out/packs")
    $file=Get-ChildItem -LiteralPath "$out/packs" -Filter 'studio.timing-*.zip'
    $zip=[IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if (Compare-Object @($zip.Entries.FullName.Replace('\','/')) @('studio.timing/TimingDemo.dll','studio.timing/plugin.json') -CaseSensitive) { throw 'Unexpected mod payload.' }
    } finally { $zip.Dispose() }
    $originalHash=(Get-FileHash -LiteralPath $file.FullName).Hash
    Invoke-Creator @('pack',$clock,'--output',"$out/packs")
    $copies=@(Get-ChildItem -LiteralPath "$out/packs" -Filter "$($file.BaseName)-*.zip")
    if ($copies.Count -ne 1 -or (Get-FileHash -LiteralPath $file.FullName).Hash -cne $originalHash) {
        throw 'Packing the same build twice must preserve the original archive and create another.'
    }
    Invoke-Creator @('doctor','--package',$copies[0].FullName)
    $manifest=[IO.File]::ReadAllText("$clock/plugin.json")
    foreach ($bad in @($manifest.Replace('studio.timing','tools.timing'),
        $manifest.Replace('riz.runs','riz.unknown'),$manifest.Replace('1.8.0','1.9.0'),
        $manifest.Replace('riz.ui.windows','riz.runs'),$manifest.Replace('TimingDemo.dll','../TimingDemo.dll'))) {
        [IO.File]::WriteAllText("$clock/plugin.json",$bad)
        Invoke-Creator @('check',$clock) -Reject
    }
    [IO.File]::WriteAllText("$clock/plugin.json",$manifest)
    Invoke-Creator @('install',$clock,'--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--once','--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--offline','--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--offline','--stage') -Reject
    Invoke-Creator @('dev',$clock,'--offline','--once') -Reject
    Invoke-Creator @('dev',$clock,'--preview','--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--offline','--preview','--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--offline','--preview','--stage') -Reject
    Invoke-Creator @('dev',$clock,'--offline','--preview','--allow-native') -Reject
    Invoke-Creator @('dev',$clock,'--offline','--preview','--once','--once') -Reject
    # A build stage is private to this invocation. A changed assembly or manifest
    # must fail verification before the callback runs even if the ID is identical.
    $previewHost=Join-Path $kit 'tools/observer-host/RizToolbox.Creator.ObserverHost.dll'
    $demoRoot=Join-Path "$clock/obj/riz-stage" ([Guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($file.FullName,$demoRoot)
    $payload=Join-Path $demoRoot 'studio.timing'
    $codeHash=(Get-FileHash "$payload/TimingDemo.dll").Hash
    $metaHash=(Get-FileHash "$payload/plugin.json").Hash
    $wrong='0'*64
    function Assert-RejectedPreview([string]$DllHash, [string]$ManifestHash) {
        # CI promotes nonzero native exits to terminating errors. The exact rejection
        # is the assertion in these two calls only. Keep all other steps strict.
        $PSNativeCommandUseErrorActionPreference=$false
        $badPreview=(& dotnet $previewHost --preview $payload $DllHash $ManifestHash 2>&1) -join ' '
        if ($LASTEXITCODE -ne 1 -or !$badPreview.Contains('changed after compilation') -or $badPreview.Contains('Loaded SDK mod:')) {
            throw "Unexpected preview exit $LASTEXITCODE. $badPreview"
        }
    }
    Assert-RejectedPreview $wrong $metaHash
    Assert-RejectedPreview $codeHash $wrong

    # Both layouts use the same cached formatter. LOCAL has a smaller text budget.
    $env:RIZ_GAME="$out/missing"
    try {
        [IO.File]::WriteAllText("$clock/Plugin.cs", $src.Replace('$"Fast {t.Fast}    Late {t.Late}"', 'new string(''x'', 37)'))
        $lines=(& dotnet $cli dev $clock --offline --preview --once 2>&1) -join "`n"
        if ($LASTEXITCODE -or !$lines.Contains('[offline-1] result: '+('x'*37)) -or
            !$lines.Contains('[offline-1] LOCAL: (empty)') -or
            !$lines.Contains('[offline-1] Result/timing Attached 1/1') -or
            !$lines.Contains('[offline-1] LocalResult/timing OutOfSpace 0/1') -or
            !$lines.Contains('[offline-2] LOCAL: 本局未采集到判定数据') -or
            !$lines.Contains('[offline-2] LocalResult/timing Attached 1/1') -or
            $lines.Contains('] HUD:') -or
            !$lines.Contains('Completed 2 synthetic runs.')) {throw "Invalid preview. $lines"}
        [IO.File]::WriteAllText("$clock/Plugin.cs", $src.Replace('$"Fast {t.Fast}    Late {t.Late}"',
            'throw new System.Exception("one-shot formatter")'))
        Invoke-Creator @('dev',$clock,'--offline','--preview','--once') -Reject
    } finally {
        [IO.File]::WriteAllText("$clock/Plugin.cs",$src)
        $env:RIZ_GAME=$null
    }
    Write-Output 'PASS Creator result preview, failed callback, text limits and staging fingerprints'
    & "$PSScriptRoot/Test-CreatorHud.ps1" -Cli $cli -Project "$out/HudDemo"
    & "$PSScriptRoot/Test-CreatorPair.ps1" -Cli $cli -OutputDirectory "$out/paired"
    & "$PSScriptRoot/Test-CreatorSettings.ps1" -Cli $cli -OutputDirectory "$out/settings"
    & "$PSScriptRoot/Test-CreatorWatch.ps1" -Cli $cli -Project "$out/WatchDemo"
    & "$PSScriptRoot/Test-CreatorWatch.ps1" -Cli $cli -Project "$out/WatchPreview" -Preview
    if (Test-Path "$out/missing") {throw 'Unsupported game directory was changed.'}
    Invoke-Creator @('new',"$out/SceneDemo",'--template','mod')
    Invoke-Creator @('check',"$out/SceneDemo")
    & "$PSScriptRoot/Test-CreatorSongs.ps1" -KitDirectory $kit -OutputDirectory $out
    $theme=Join-Path $out 'mint-sky'
    Invoke-Creator @('new',$theme,'--template','theme')
    Invoke-Creator @('check',$theme)
    Invoke-Creator @('build',$theme)
    $manifest=Get-Content "$theme/theme.json" -Raw
    foreach($invalid in @($manifest.Replace('#3BCFC9','wrong'), $manifest.Replace('27110683','100'),
        $manifest.Replace('mint-sky','../escape'),$manifest.Replace('{','{"unexpected": true,'),
        $manifest.Replace('{','{"id":"another",'))) {
        [IO.File]::WriteAllText("$theme/theme.json",$invalid)
        Invoke-Creator @('check',$theme) -Reject
    }
    [IO.File]::WriteAllText("$theme/theme.json",$manifest)
    Invoke-Creator @('pack',$theme,'--output',"$out/packs")
    Invoke-Creator @('pack',$theme,'--output',"$out/packs") -Reject
    $themeJson=$manifest|ConvertFrom-Json
    $themeJson.id='night-sky'
    $themeJson|Add-Member -NotePropertyName background -NotePropertyValue @{scene='MainMenu';name='Background';png='sky.png'}
    $themeJson|Add-Member -NotePropertyName fonts -NotePropertyValue @(@{scene='MainMenu';name='Label';builtin='Arial.ttf'})
    $themeJson|ConvertTo-Json -Depth 6|Set-Content "$theme/theme.json" -Encoding utf8
    Invoke-Creator @('check',$theme) -Reject
    Copy-Item "$song/cover.png" "$theme/sky.png"
    Invoke-Creator @('pack',$theme,'--output',"$out/packs")
    $zip=[IO.Compression.ZipFile]::OpenRead("$out/packs/night-sky.zip")
    try {
        if(Compare-Object @($zip.Entries.FullName) @('theme.json','sky.png') -CaseSensitive){throw 'Unexpected theme contents.'}
    } finally { $zip.Dispose() }
    [IO.File]::WriteAllText("$theme/extra.dll","inert")
    Invoke-Creator @('check',$theme) -Reject
    Write-Output 'PASS Creator color and image themes, version, duplicate, paths, missing assets and extra code'
    Invoke-Creator @('doctor','--json') -Reject
    Invoke-Creator @('doctor','--package',$file.FullName,'--game',$out) -Reject
    Invoke-Creator @('doctor','--package',$file.FullName)
    & "$PSScriptRoot/Test-CreatorPackage.ps1" -Cli $cli -ModZip $file.FullName -OutputDirectory $out
    Write-Output 'PASS Creator SDK and no-code projects, single manifest, validation and version guards'
} finally { $env:RIZ_GAME=$prior }
