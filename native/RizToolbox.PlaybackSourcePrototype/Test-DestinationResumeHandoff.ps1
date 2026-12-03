#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FixtureDirectory,
    [string]$PublicationDirectory = (Join-Path $PSScriptRoot '../../artifacts')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
. (Join-Path $PSScriptRoot '../../scripts/PackageDistribution.Common.ps1')

$fixtureRoot = (Resolve-Path -LiteralPath $FixtureDirectory).Path
$publication = (Resolve-Path -LiteralPath $PublicationDirectory).Path
$packageManifestPath = Join-Path $publication 'package-manifest.json'
$buildManifestPath = Join-Path $fixtureRoot 'native-build-result.json'

function Read-InputIdentity([string]$Path) {
    Assert-DistributionPathWithoutLinks $Path
    $file = Get-Item -LiteralPath $Path
    return @{ path = $file.FullName; sha256 = (Get-DistributionHash $file.FullName); bytes = $file.Length }
}

$packageManifest = Read-InputIdentity $packageManifestPath
$buildManifest = Read-InputIdentity $buildManifestPath
$package = Get-Content -LiteralPath $packageManifest.path -Raw | ConvertFrom-Json -AsHashtable
$build = Get-Content -LiteralPath $buildManifest.path -Raw | ConvertFrom-Json -AsHashtable
if ($package.schemaVersion -ne 3 -or $package.packageKind -cne 'Runtime' -or
    $build.kind -cne 'owned-progress-resource-native-build' -or $build.passed -ne $true) {
    throw 'Use a packaged Runtime publication and an independently built ProgressResource fixture.'
}

$fixture = Read-InputIdentity (Join-Path $fixtureRoot 'ProgressResourceNativeFixture.exe')
$fixtureRows = @($build.files | Where-Object { [IO.Path]::GetFileName($_.path) -ceq 'ProgressResourceNativeFixture.exe' })
if ($fixtureRows.Count -ne 1 -or $fixtureRows[0].sha256 -cne $fixture.sha256 -or $fixtureRows[0].bytes -ne $fixture.bytes) {
    throw 'The fixture executable differs from its build manifest.'
}

function Read-PackagedHelper([string]$Name) {
    $relative = "BepInEx/plugins/RizToolbox/$Name"
    $entries = @($package.files | Where-Object path -CEQ $relative)
    $actual = Read-InputIdentity (Join-Path $publication "package/$relative")
    if ($entries.Count -ne 1 -or $entries[0].sha256 -cne $actual.sha256) {
        throw "Packaged helper hash mismatch for $relative."
    }
    return $actual
}

$source = Read-PackagedHelper 'RizToolbox.PlaybackSourcePrototype.dll'
$single = Read-PackagedHelper 'RizToolbox.SingleReturn.Prototype.dll'
$inputs = @($packageManifest, $buildManifest, $fixture, $source, $single)
function Confirm-InputIdentities {
    foreach ($inputFile in $inputs) {
        $actual = Read-InputIdentity $inputFile.path
        if ($actual.sha256 -cne $inputFile.sha256 -or $actual.bytes -ne $inputFile.bytes) {
            throw "Input changed during the test at $($inputFile.path)."
        }
    }
}

$modes = @(
    'destination-late-resume-leaves-handoff',
    'destination-late-resume-leaves-handoff-phase-six-write',
    'destination-late-resume-leaves-handoff-wrong-site'
)
$results = foreach ($mode in $modes) {
    Confirm-InputIdentities
    $lines = @(& $fixture.path $source.path $mode $single.path)
    $exitCode = $LASTEXITCODE
    $lines | Set-Content -LiteralPath (Join-Path $fixtureRoot "single-return-$mode.log") -Encoding utf8
    if ($exitCode -ne 0 -or $lines.Count -eq 0) { throw "Dual-DLL case $mode exited with $exitCode." }
    $result = $lines[-1] | ConvertFrom-Json -AsHashtable
    if ($result.kind -cne 'owned-progress-resource-source-helper' -or $result.mode -cne $mode -or
        $result.singleReturnCoordinator -ne $true -or $result.passed -ne $true -or
        $result.checks -le 0 -or $result.failures -ne 0 -or $result.gameExecuted -ne $false) {
        throw "Dual-DLL case $mode did not verify its native result."
    }
    $result
}
Confirm-InputIdentities
$reportPath = Join-Path $fixtureRoot 'single-return-handoff-result.json'
$report = @{ kind = 'packaged-destination-resume-handoff'; passed = $true; inputs = $inputs; modes = $results }
$report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $reportPath -Encoding utf8
$report | ConvertTo-Json -Depth 6 -Compress | Write-Output
