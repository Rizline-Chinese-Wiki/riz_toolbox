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
function Invoke-Creator([string[]]$Options,[switch]$Reject) {
    $PSNativeCommandUseErrorActionPreference=$false
    $log=@(& dotnet $cli @Options 2>&1)
    if (($LASTEXITCODE -eq 0) -eq [bool]$Reject) {
        throw "Unexpected Creator exit $LASTEXITCODE for $Options. $($log -join ' ')"
    }
    if (!$Reject) { $log | Out-Host }
}
$prior=$env:RIZ_GAME
try {
    $env:RIZ_GAME=$null
    Invoke-Creator @('doctor')
    Invoke-Creator @('new',$clock,'--template','timing','--id','studio.timing')
    Invoke-Creator @('new',$clock,'--template','mod') -Reject
    Invoke-Creator @('check',$clock)
    $src=Get-Content "$clock/Plugin.cs" -Raw
    if (!$src.Contains('namespace TimingDemo;') -or !$src.Contains(': RizMod') -or $src.Contains('studio.timing')) {throw 'Incorrect template.'}
    Invoke-Creator @('build',$clock)
    if (Test-Path "$clock/bin/packages") {throw 'build must not pack.'}
    Invoke-Creator @('pack',$clock,'--output',"$out/packs")
    $file=Get-ChildItem -LiteralPath "$out/packs" -Filter 'studio.timing-*.zip'
    $zip=[IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if (Compare-Object @($zip.Entries.FullName.Replace('\','/')) @('studio.timing/TimingDemo.dll','studio.timing/plugin.json') -CaseSensitive) { throw 'Unexpected mod payload.' }
    } finally { $zip.Dispose() }
    $manifest=[IO.File]::ReadAllText("$clock/plugin.json")
    foreach ($bad in @($manifest.Replace('riz.runs','riz.unknown'),$manifest.Replace('1.8.0','1.9.0'),
        $manifest.Replace('riz.ui.windows','riz.runs'),$manifest.Replace('TimingDemo.dll','../TimingDemo.dll'))) {
        [IO.File]::WriteAllText("$clock/plugin.json",$bad)
        Invoke-Creator @('check',$clock) -Reject
    }
    [IO.File]::WriteAllText("$clock/plugin.json",$manifest)
    Invoke-Creator @('install',$clock,'--game',"$out/missing") -Reject
    Invoke-Creator @('dev',$clock,'--once','--game',"$out/missing") -Reject
    if (Test-Path "$out/missing") {throw 'Unsupported game directory was changed.'}
    Invoke-Creator @('new',"$out/SceneDemo",'--template','mod')
    Invoke-Creator @('check',"$out/SceneDemo")
    Invoke-Creator @('new',$song,'--template','song')
    Invoke-Creator @('check',$song)
    Invoke-Creator @('pack',$song,'--output',"$out/packs")
    if (!(Test-Path "$out/packs/my-song.zip")) {throw 'Missing song archive.'}
    Write-Output 'PASS Creator SDK and no-code projects, single manifest, validation and version guards'
} finally { $env:RIZ_GAME=$prior }
