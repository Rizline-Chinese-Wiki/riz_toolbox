#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/RizToolbox.Compatibility.Tests'
$work=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $work){throw 'Supply a fresh test output directory.'}
[void][IO.Directory]::CreateDirectory($work)
function Build-Probe([string]$Project,[string]$Label){
    & dotnet build $Project -m:1 --nologo -c Release -o "$work/build/$Label" --verbosity quiet *> "$work/$Label.log"
    if($LASTEXITCODE){Get-Content "$work/$Label.log" -Tail 14;throw "Building $Label failed"}
}
Build-Probe "$source/RizToolbox.Compatibility.Tests.csproj" 'runner'
foreach($id in 'Config','Dependency','Events','Sdk','Review'){Build-Probe "$source/$id/$id.csproj" $id}
foreach($scenario in 'shared','missing','wrong-root'){
    $root=Join-Path $work $scenario
    foreach($name in 'BepInEx/plugins/Community','BepInEx/config','mods/fixture.riz.sdk'){
        [void][IO.Directory]::CreateDirectory("$root/$name")
    }
    # Only the name is used by BepInEx.Paths. This is deliberately not a PE image.
    [IO.File]::WriteAllText("$root/TestHost.exe",'fixture')
    [IO.File]::WriteAllLines("$root/BepInEx/config/fixture.riz.config.cfg",@('[General]', 'Value = 23'))
    foreach($name in 'Config','Dependency','Events'){
        if($scenario -eq 'missing' -and $name -eq 'Config'){continue}
        Copy-Item -LiteralPath "$work/build/$name/$name.dll" -Destination "$root/BepInEx/plugins/Community"
    }
    foreach($file in 'Sdk.dll','plugin.json'){
        Copy-Item -LiteralPath "$work/build/Sdk/$file" -Destination "$root/mods/fixture.riz.sdk"
    }
    & dotnet --roll-forward Major "$work/build/runner/RizToolbox.Compatibility.Tests.dll" $root $scenario *> "$work/$scenario.log"
    $code=$LASTEXITCODE
    Get-Content -LiteralPath "$work/$scenario.log" -Tail 14
    if($code -or !(Select-String -Quiet -Path "$work/$scenario.log" -SimpleMatch "PASS scenario=$scenario checks=")){
        throw "$scenario failed with exit $code"
    }
}

$repo=Split-Path $PSScriptRoot -Parent
Build-Probe "$repo/tests/RizToolbox.Community.Tests/RizToolbox.Community.Tests.csproj" 'inspector'
& dotnet "$work/build/inspector/RizToolbox.Community.Tests.dll" "$repo/.tools/bepinex-789/BepInEx/core" "$work/build" $work
if($LASTEXITCODE){throw "Community inventory failed with exit $LASTEXITCODE"}
