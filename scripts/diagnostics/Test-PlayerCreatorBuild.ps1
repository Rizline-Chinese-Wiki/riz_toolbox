#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DistributionDirectory,
    [Parameter(Mandatory)][string]$CreatorDirectory,
    [Parameter(Mandatory)][string]$SampleDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
. (Join-Path $scripts 'PlayerCreator.Common.ps1')
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
Assert-DistributionPathWithoutLinks $out
if (Test-Path -LiteralPath $out) { throw 'Use an empty test destination.' }
$null = New-Item -ItemType Directory -Path $out
$kit = Join-Path $out 'creator'
$samples = Join-Path $out 'samples'
Copy-Item -LiteralPath $CreatorDirectory -Destination $kit -Recurse
Copy-Item -LiteralPath $SampleDirectory -Destination $samples -Recurse
$manifest = Get-Content -LiteralPath "$DistributionDirectory/package-manifest.json" -Raw | ConvertFrom-Json
Assert-RuntimeDistribution "$DistributionDirectory/package" $manifest Runtime
Assert-PlayerCreatorBuild $kit $manifest $samples

function Expect-Mismatch([string]$Reason) {
    try { Assert-PlayerCreatorBuild $kit $manifest $samples }
    catch {
        if (!$_.Exception.Message.Contains($Reason)) { throw }
        Write-Output "PASS rejected mismatched $Reason"
        return
    }
    throw "Accepted mismatched $Reason"
}

foreach ($name in 'RizToolbox.Loader.dll','profiles/steam-27110683.json') {
    $row = $manifest.files | Where-Object path -CEQ "BepInEx/plugins/RizToolbox/$name"
    $old = $row.sha256
    $row.sha256 = '0' * 64
    Expect-Mismatch $name
    $row.sha256 = $old
}
foreach ($path in 'tools/observer-host/RizToolbox.Sdk.dll','tools/tools.local-catalog/RizToolbox.Examples.dll',
    'tools/observer-host/RizToolbox.Be789.Settings.dll','samples/PlayKeys/Plugin.cs','samples/ModManager/Installed.cs') {
    $file = Join-Path $kit $path
    $before = [IO.File]::ReadAllBytes($file)
    [IO.File]::AppendAllText($file,'changed')
    Expect-Mismatch ([IO.Path]::GetFileName($path))
    [IO.File]::WriteAllBytes($file,$before)
}
$stamp = "$kit/sdk/player-build.json"
$before = [IO.File]::ReadAllBytes($stamp)
$record = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
$record.referenceSha256 = '0' * 64
$record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $stamp
Expect-Mismatch 'referenceSha256'
[IO.File]::WriteAllBytes($stamp,$before)
$sample = Get-ChildItem -LiteralPath $samples -File -Filter 'sample.play-keys-*.zip'
[IO.File]::AppendAllText($sample.FullName,'changed')
Expect-Mismatch $sample.Name
try {
    & "$scripts/New-Player.ps1" -DistributionDirectory $DistributionDirectory -CreatorDirectory $kit `
        -SampleDirectory $samples -OutputDirectory "$out/unexpected" -BundleOnly
    throw 'Published a changed sample.'
} catch {
    if (!$_.Exception.Message.Contains($sample.Name) -or (Test-Path -LiteralPath "$out/unexpected")) { throw }
}
Write-Output 'PASS package verification runs before creating Player output'
