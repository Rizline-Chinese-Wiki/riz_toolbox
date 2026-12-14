#requires -Version 7.2
# Exercise the installers from two extracted delivery ZIPs in a fresh directory.
# Only the executable and GameAssembly are copied from the source. Neither runs.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$GameDirectory,
      [Parameter(Mandatory)][string]$RuntimeDelivery,
      [Parameter(Mandatory)][string]$BasicDelivery,
      [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) {throw 'Close the game first.'}
$source=(Resolve-Path -LiteralPath $GameDirectory).Path
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if (Test-Path -LiteralPath $Out) {throw 'Output must be a fresh directory.'}
foreach ($parent in @($source, $RuntimeDelivery, $BasicDelivery)) {
    $base=[IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $parent).Path)
    if ($Out.StartsWith($base+[IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Keep evidence outside the game and delivery directories.'
    }
}
for ($p=Split-Path -Parent $Out; $p; $p=Split-Path -Parent $p) {
    if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw "Linked destination $p"}
}
$null=New-Item -ItemType Directory -Path $Out
$fixture=(New-Item -ItemType Directory -Path "$Out/test game").FullName
$data=Join-Path $fixture 'BepInEx/RizToolbox'
$journal=Join-Path $data 'installation.json'
$original=@{}
foreach ($file in 'Rizline.exe','GameAssembly.dll') {
    $original[$file]=(Get-FileHash -LiteralPath "$source/$file").Hash
    [IO.File]::Copy("$source/$file","$fixture/$file")
}
if ($original['GameAssembly.dll'] -cne '426A5482C4A6F67055EF0D1E9EF67B246E4334DC8FC776D5071367DA5E2307BA') {
    throw 'Expected Steam 27110683.'
}
$runtime=(Resolve-Path -LiteralPath $RuntimeDelivery).Path
$basic=(Resolve-Path -LiteralPath $BasicDelivery).Path
$reports=[Collections.Generic.List[object]]::new()
function Read-Journal {
    $doc=Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
    if ($doc.gameRoot -ine $fixture -or $doc.owner -cne 'riz_toolbox' -or @($doc.pending).Count) {
        throw 'Unexpected installation ownership or unfinished transaction.'
    }
    $doc
}
function Check-Original {
    foreach ($leaf in $original.Keys) {
        if ((Get-FileHash -LiteralPath "$fixture/$leaf").Hash -cne $original[$leaf]) {throw "Changed original $leaf"}
    }
}
function Test-DeliveryInstall([string]$Delivery,[string]$Step,[int]$PluginCount) {
    $package=Get-Content -LiteralPath "$Delivery/artifacts/package-manifest.json" -Raw | ConvertFrom-Json
    if ($package.targetSteamBuildId -ne 27110683 -or $package.version -cne '0.4.0' -or
        $package.packageKind -cne 'Runtime' -or @($package.basicPlugins).Count -ne $PluginCount) {
        throw "Unexpected distribution at $Step."
    }
    & "$Delivery/scripts/Install.ps1" -GameDirectory $fixture -DistributionDirectory "$Delivery/artifacts" *> "$Out/$Step.log"
    $state=Read-Journal
    $installed=@{}
    foreach ($row in $state.files) { $installed.Add($row.path.Replace('\','/'),$row.sha256) }
    foreach ($row in $package.files) {
        if ($installed[$row.path] -ine $row.sha256 -or
            (Get-FileHash -LiteralPath "$fixture/$($row.path)").Hash -ine $row.sha256) {
            throw "Missing or changed package file at $Step $($row.path)"
        }
    }
    foreach ($name in 'winhttp.dll','doorstop_config.ini','BepInEx/core/dobby.dll') {
        if ($installed[$name] -ine (Get-FileHash -LiteralPath "$fixture/$name").Hash) {throw "Invalid loader file $name"}
    }
    Check-Original
    $reports.Add([ordered]@{step=$Step;files=$package.files.Count;owned=$installed.Count;plugins=$PluginCount})
    Write-Output "PASS $Step"
}

Test-DeliveryInstall $runtime 'install-runtime' 0
$config=Join-Path $data 'runtime.json'
$custom=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
if ($custom.mode -cne 'Standard' -or $custom.enableProofPlugins) {throw 'Unexpected defaults.'}
$custom.logLevel='Warning'
$custom | ConvertTo-Json | Set-Content -LiteralPath $config -Encoding utf8
$userFile=Join-Path $data 'activation.json'
[IO.File]::WriteAllText($userFile,'{"schemaVersion":1,"data":[]}')
$customHash=(Get-FileHash -LiteralPath $config).Hash
$userHash=(Get-FileHash -LiteralPath $userFile).Hash
function Check-Preserved {
    if ((Get-FileHash -LiteralPath $config).Hash -cne $customHash -or
        (Get-FileHash -LiteralPath $userFile).Hash -cne $userHash) {throw 'Configuration or activation changed.'}
}
Test-DeliveryInstall $basic 'upgrade-basic' 3
Check-Preserved
$beforeRemoval=Read-Journal
& "$basic/scripts/Uninstall.ps1" -GameDirectory $fixture *> "$Out/uninstall.log"
$removed=Read-Journal
if (@($removed.files).Count -ne 1 -or $removed.files[0].path.Replace('\','/') -ine 'BepInEx/RizToolbox/runtime.json') {
    throw 'Uninstall ownership should retain only the modified configuration.'
}
foreach ($row in $beforeRemoval.files) {
    if ($row.path -ine $removed.files[0].path -and (Test-Path -LiteralPath "$fixture/$($row.path)")) {
        throw "Uninstall left an unmodified file $($row.path)"
    }
}
Check-Original
Check-Preserved
$reports.Add([ordered]@{step='uninstall';retainedModified=1})
Write-Output 'PASS uninstall and preserve user files'
Test-DeliveryInstall $basic 'reinstall-basic' 3
Check-Preserved
[ordered]@{steamBuild=27110683;version='0.4.0';steps=$reports;gameLaunched=$false;preserved=$true} |
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$Out/results.json"
