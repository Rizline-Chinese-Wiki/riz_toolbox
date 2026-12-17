#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Synthetic')]
param(
    [Parameter(Mandatory, ParameterSetName='GameImages')][string]$OldGameDirectory,
    [Parameter(Mandatory, ParameterSetName='GameImages')][string]$NewGameDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ordinary = Join-Path $PSScriptRoot 'Install.ps1'
$advanced = Join-Path $PSScriptRoot 'Install-EngineTransportCandidate.ps1'
$sourceRoots = @()
if ($PSCmdlet.ParameterSetName -eq 'GameImages') {
    $oldRoot = (Resolve-Path -LiteralPath $OldGameDirectory).Path
    $newRoot = (Resolve-Path -LiteralPath $NewGameDirectory).Path
    $sourceRoots = @($oldRoot, $newRoot)
}
$fixtureRoot = [IO.Path]::GetFullPath($OutputDirectory)
foreach ($inputRoot in $sourceRoots) {
    $relative = [IO.Path]::GetRelativePath($inputRoot, $fixtureRoot)
    if (-not [IO.Path]::IsPathFullyQualified($relative) -and $relative -ne '..' -and
        -not $relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar, [StringComparison]::Ordinal)) {
        throw 'Use an output path outside both source game directories.'
    }
}
if (Test-Path -LiteralPath $fixtureRoot) { throw 'Use a fresh output directory.' }

function Get-SourceSnapshot([string]$Root) {
    $entries = foreach ($item in Get-ChildItem -LiteralPath $Root -Force -Recurse | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($Root, $item.FullName)
        $hash = if (-not $item.PSIsContainer) { (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash }
        [ordered]@{ path = $relative; directory = $item.PSIsContainer; sha256 = $hash; modified = $item.LastWriteTimeUtc.Ticks }
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @($entries) -Depth 3 -Compress))
    [ordered]@{
        entries = @($entries).Count
        sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
        rootModified = (Get-Item -LiteralPath $Root).LastWriteTimeUtc.Ticks
    }
}

function Read-Compatibility([string]$Entry, [string]$Directory) {
    function Get-Process { throw 'A compatibility query checked for a running process.' }
    & $Entry -GameDirectory $Directory -CheckCompatibility | ConvertFrom-Json
}

function Assert-Compatibility([string]$Directory, $ExpectedBuildId, [string]$ExpectedHost, [string]$ExpectedAdvanced, [bool]$ExpectedEligible) {
    $first = Read-Compatibility $ordinary $Directory
    $second = Read-Compatibility $advanced $Directory
    if (($first | ConvertTo-Json -Depth 4 -Compress) -cne ($second | ConvertTo-Json -Depth 4 -Compress)) {
        throw 'The two compatibility commands disagreed.'
    }
    $fingerprint = (Get-FileHash -LiteralPath (Join-Path $Directory 'GameAssembly.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($first.kind -cne 'game-build-compatibility' -or $first.schemaVersion -ne 1 -or $first.steamBuildId -ne $ExpectedBuildId -or
        $first.ordinaryHost.status -cne $ExpectedHost -or $first.advancedRuntime.status -cne $ExpectedAdvanced -or
        $first.ordinaryHost.eligibleByBuild -ne ($ExpectedEligible -or $ExpectedBuildId -eq 27110683) -or
        $first.advancedRuntime.eligibleByBuild -ne $ExpectedEligible -or
        $first.advancedRuntime.readOnlyClockCodeProfileAvailable -ne ($null -ne $ExpectedBuildId) -or
        $first.gameAssemblySha256 -cne $fingerprint) {
        throw "Incorrect compatibility for $Directory."
    }
    return $first
}

function Assert-Refused([scriptblock]$Attempt, [string]$ExpectedMessage) {
    try { & $Attempt | Out-Null }
    catch {
        if (-not $_.Exception.Message.Contains($ExpectedMessage, [StringComparison]::Ordinal)) { throw }
        return
    }
    throw "Expected refusal: $ExpectedMessage"
}

function Assert-InstallGate([string]$Directory, [string]$OrdinaryMessage, [string]$AdvancedMessage) {
    # All writes for these negative install cases target disposable fixtures.
    # An unrelated live Rizline session must not mask the build refusal under test.
    if ([IO.Path]::GetDirectoryName($Directory) -ne $fixtureRoot) { throw 'Expected an isolated install fixture.' }
    function Get-Process { }
    Assert-Refused { & $ordinary -GameDirectory $Directory } $OrdinaryMessage
    Assert-Refused {
        & $advanced -GameDirectory $Directory -CandidateDirectory $fixtureRoot -Python 'fixture-not-executed' -ValidateOnly
    } $AdvancedMessage
}

function New-GameFixture([string]$Name) {
    $directory = Join-Path $fixtureRoot $Name
    $null = New-Item -ItemType Directory -Path $directory -Force
    [IO.File]::WriteAllText((Join-Path $directory 'Rizline.exe'), 'compatibility fixture')
    return $directory
}

$before = @{}
foreach ($root in $sourceRoots) { $before[$root] = Get-SourceSnapshot $root }

$unknown = New-GameFixture 'unknown'
[IO.File]::WriteAllText((Join-Path $unknown 'GameAssembly.dll'), 'unknown build')
$results = @(Assert-Compatibility $unknown $null 'unknown-build' 'unknown-build' $false)
function Test-RunningHostQuery {
    $root = New-GameFixture 'running-host'
    [IO.File]::WriteAllText((Join-Path $root 'GameAssembly.dll'), 'unknown build')
    $reportDirectory = Join-Path $root 'BepInEx/RizToolbox'
    [IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
    $reportPath = Join-Path $reportDirectory 'runtime-startup.json'
    $start = [datetime]::UtcNow.AddMinutes(-10)
    $instance = [pscustomobject]@{ Id = 625; Path = Join-Path $root 'Rizline.exe'; StartTime = $start; HasExited = $false }
    function Get-Process { $instance }
    $report = @{ schemaVersion = 1; installationState = 'Ready'; hostState = 'FirstTickReturned'; firstHostTickSequence = 1 }
    function QueryStatus($entry) {
        (& $entry -GameDirectory $root -CheckCompatibility -IncludeRunningHost | ConvertFrom-Json).runningHost
    }
    foreach ($entry in $ordinary, $advanced) {
        $report.processId = 624
        $report.observedAtUtc = $start.AddMinutes(1)
        [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json))
        if ((QueryStatus $entry).status -ne 'no-current-report') { throw 'Accepted a report from another process.' }
        $report.processId = $instance.Id
        $report.observedAtUtc = $start.AddMinutes(-1)
        [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json))
        if ((QueryStatus $entry).status -ne 'no-current-report') { throw 'Accepted a reused PID with a previous start time.' }
        $report.observedAtUtc = $start.AddMinutes(1)
        [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json))
        $current = QueryStatus $entry
        if ($current.status -ne 'current-report' -or $current.hostState -ne 'FirstTickReturned' -or
            $current.firstHostTickSequence -ne 1) { throw 'The current process startup report was lost.' }
    }
}
Test-RunningHostQuery
$lockPath = Join-Path $unknown '.riz_toolbox.install.lock'
if (Test-Path -LiteralPath $lockPath) { throw 'A read-only query left an installation lock file.' }
$lease = [IO.File]::Open($lockPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try { Assert-Compatibility $unknown $null 'unknown-build' 'unknown-build' $false | Out-Null }
finally { $lease.Dispose() }
Assert-InstallGate $unknown 'Unrecognized game build' 'Unsupported actual game build'

if ($sourceRoots.Count) {
    $results += @(
        (Assert-Compatibility $oldRoot 25977441 'supported-build' 'requires-runtime-admission' $true)
        (Assert-Compatibility $newRoot 27110683 'requires-matched-preview' 'requires-matched-candidate' $true)
    )
    $oldCopy = New-GameFixture 'old'
    $newCopy = New-GameFixture 'new'
    Copy-Item -LiteralPath (Join-Path $oldRoot 'GameAssembly.dll') -Destination $oldCopy
    Copy-Item -LiteralPath (Join-Path $newRoot 'GameAssembly.dll') -Destination $newCopy
    [IO.File]::WriteAllText((Join-Path $oldCopy 'winhttp.dll'), 'foreign loader')
    Assert-InstallGate $oldCopy 'Existing loader installation' 'Foreign loader entry refused'
    Assert-InstallGate $newCopy 'Specify the matching Steam 27110683 preview' 'Specify the matching Steam 27110683 transport candidate'
}

$originalTrees = foreach ($root in $sourceRoots) {
    $after = Get-SourceSnapshot $root
    if ($before[$root].sha256 -cne $after.sha256 -or $before[$root].rootModified -ne $after.rootModified) {
        throw "An original game tree changed during compatibility checks: $root"
    }
    [ordered]@{ path = $root; entries = $after.entries; sha256 = $after.sha256; unchanged = $true }
}

[ordered]@{
    kind = 'install-game-build-compatibility-checks'
    passed = $true
    mode = $PSCmdlet.ParameterSetName
    builds = $results
    queriedWithExclusiveInstallLock = $true
    originalTrees = @($originalTrees)
} | ConvertTo-Json -Depth 8
