#requires -Version 7.2
# Opt-in LOCAL distribution. This never starts the game or changes an installation.
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory,ParameterSetName='Build')][string]$KernelDirectory,
    [Parameter(Mandatory,ParameterSetName='Build')][string]$InteriorClosurePath,
    [Parameter(Mandatory,ParameterSetName='Build')][string]$ColdTracePath,
    [Parameter(Mandatory,ParameterSetName='Pack')][string]$EvidenceManifest,
    [string]$LocalLibraryDirectory,
    [ValidateRange(1,4)][int]$Workers = 1,
    [Parameter(ParameterSetName='Pack')][string]$ResumePartialProof
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')
. (Join-Path $PSScriptRoot 'EngineTransportPackage.Common.ps1')
. (Join-Path $PSScriptRoot 'PackageDistribution.Common.ps1')
$repo=Split-Path -Parent $PSScriptRoot
$game=Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $GameDirectory).Path -Directory
$image=Get-EnginePackageFile $game 'GameAssembly.dll'
$target=Get-EngineTransportTarget @{targetSteamBuildId=27110683;schemaVersion=3;packageKind='Runtime'}
Assert-EnginePackage ((Get-EnginePackageHash $image) -ceq $target.Hash) 'Steam 27110683 GameAssembly.dll required.'
$work=Assert-EngineOrdinaryPath ($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)) -MayNotExist
Assert-EnginePackage (!(Test-Path -LiteralPath $work) -and !$work.StartsWith($game+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) 'use a fresh build directory outside the game.'
$python=Assert-RizPythonModules

function Invoke-PreviewStep([string]$Script,[hashtable]$Options) {
    $arguments=@(foreach ($key in $Options.Keys) { "-$key"; $Options[$key] })
    Write-Host "Running $Script"
    & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File (Join-Path $PSScriptRoot $Script) @arguments
    if ($LASTEXITCODE) { throw "LOCAL preview step failed ($LASTEXITCODE) in $Script" }
}

$roles=@('engine','helper','playback','managed','adoption','mapped','admission','sources','retirement','references')
if ($PSCmdlet.ParameterSetName -eq 'Build') {
    $kernel=Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $KernelDirectory).Path -Directory
    $closure=Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $InteriorClosurePath).Path
    $trace=Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $ColdTracePath).Path
    $null=New-Item -ItemType Directory -Path $work
    $paths=[ordered]@{}
    foreach($role in $roles){ $paths[$role]=Join-Path $work $role }
    $paths | ConvertTo-Json | Set-Content -LiteralPath "$work/evidence-paths.json" -Encoding utf8
    Invoke-PreviewStep 'Prepare-Dependencies.ps1' @{}
    $dobby=Get-EnginePackageFile $repo '.tools/bepinex-789/BepInEx/core/dobby.dll'
    Invoke-PreviewStep 'Build-DoorstopTransport.ps1' @{OutputDirectory="$work/doorstop"}
    Invoke-PreviewStep 'Build-EngineTransportProductionCandidate.ps1' @{
        OutputDirectory=$paths.engine;GameDirectory=$game;DoorstopDirectory="$work/doorstop";KernelDirectory=$kernel
        InteriorClosurePath=$closure;ColdTracePath=$trace;Python=$python
    }
    Invoke-PreviewStep 'Build-JudgeContext.ps1' @{OutputDirectory=$paths.helper;Steam27110683GameAssembly=$image;DobbyPath=$dobby}
    Invoke-PreviewStep 'Build-PlaybackRuntime.ps1' @{OutputDirectory=$paths.playback}
    Invoke-PreviewStep 'Build-InitializationAbiFixture.ps1' @{OutputDirectory="$work/abi"}
    Invoke-PreviewStep 'Test-ActiveRetirementSnapshot.ps1' @{
        OutputDirectory="$work/snapshot";InitializationContextHelper="$($paths.helper)/RizToolbox.JudgeContext.dll"
        InitializationAbiFixture="$work/abi/RizToolbox.InitializationAbiFixture.dll";DobbyPath=$dobby
        TransportProfileSource="$($paths.engine)/NativeEngineTransportProfile.Generated.cs"
    }
    $snapshot="$work/snapshot/test-result.json"
    Invoke-PreviewStep 'Build-EngineTransportManagedCandidate.ps1' @{
        OutputDirectory=$paths.managed;SourceSnapshotManifest=$snapshot;NativeBuildDirectory=$paths.engine
    }
    Invoke-PreviewStep 'Test-FirstInstallManaged.ps1' @{
        OutputDirectory=$paths.adoption;GameAssemblyPath=$image;DobbyPath=$dobby;HelperDirectory=$paths.helper
        ManagedAssemblyPath="$work/snapshot/checks/Runtime/bin/RizToolbox.Runtime.Tests.dll";SourceSnapshotManifest=$snapshot
    }
    Invoke-PreviewStep 'Test-TweenAdmissionNative.ps1' @{OutputDirectory=$paths.admission;HelperDirectory=$paths.helper}
    Invoke-PreviewStep 'Test-TweenSourcesNative.ps1' @{OutputDirectory=$paths.sources}
    Invoke-PreviewStep 'Test-TweenRetirementNative.ps1' @{OutputDirectory=$paths.retirement}
    Invoke-PreviewStep 'Test-TweenSourceReferencesNative.ps1' @{OutputDirectory=$paths.references}
    Invoke-PreviewStep 'Test-FirstInstallUnknownNative.ps1' @{
        OutputDirectory="$work/partial";GameAssemblyPath=$image;DobbyPath=$dobby;HelperDirectory=$paths.helper
    }
    Invoke-PreviewStep 'Test-FirstInstallMappedNative.ps1' @{
        OutputDirectory=$paths.mapped;GameAssemblyPath=$image;DobbyPath=$dobby;HelperDirectory=$paths.helper
        SinglePartialProof="$work/partial/fixture-result.json";Workers=$Workers
    }
} else {
    # A manifest only selects paths to existing local evidence. Packing still
    # checks every receipt, the actual game, compiled sources and binaries.
    $paths=Read-EnginePackageJson (Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $EvidenceManifest).Path)
    Assert-EnginePackage (!(Compare-Object $roles @($paths.Keys) -CaseSensitive)) 'unexpected preview component directories.'
    foreach ($role in $roles) { $paths[$role]=Assert-EngineOrdinaryPath $paths[$role] -Directory }
    if ($ResumePartialProof) {
        & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File (Join-Path $PSScriptRoot 'Test-FirstInstallMappedNative.ps1') `
            -OutputDirectory $paths.mapped -GameAssemblyPath $image -DobbyPath (Get-EnginePackageFile $repo '.tools/bepinex-789/BepInEx/core/dobby.dll') `
            -HelperDirectory $paths.helper -Workers $Workers -Resume -SinglePartialProof (Resolve-Path -LiteralPath $ResumePartialProof).Path
        if ($LASTEXITCODE) { throw 'Failed to resume the pinned mapped checks.' }
    }
    $null=New-Item -ItemType Directory -Path $work
}

$helper=Read-EnginePackageJson (Get-EnginePackageFile $paths.helper 'native-manifest.json')
Assert-EngineTransportOperationTarget $target $helper
$primary=Get-EnginePackageFile $paths.helper 'local-profile/Steam27110683FirstInstall.generated.h'
& $python -B (Join-Path $PSScriptRoot 'verify-first-install-operation-profile.py') --game-assembly $image --profile $primary --output-json "$work/operation-profile.json"
if ($LASTEXITCODE) { throw 'Independent Steam operation verification failed.' }

# Stage from the exact frozen build without replacing the ordinary bin/Release output.
$managedPath=Get-EnginePackageFile $paths.managed 'managed-build-manifest.json'
$managed=Read-EnginePackageJson $managedPath
$snapshot=Split-Path -Parent $managed.sourceSnapshot.manifestPath
$checked=Read-EnginePackageJson $managed.sourceSnapshot.manifestPath
Assert-EnginePackage ($managed.passed -and $managed.productionAdmissionGranted -and $checked.passed -and
    $checked.child.configuration -ceq 'Release' -and $checked.child.transportProfileSha256 -ceq $managed.generatedSource.sha256) 'a matching Release snapshot with engine admission is required.'
foreach ($row in $managed.files) {
    $file=Get-EnginePackageFile $paths.managed "managed/$([IO.Path]::GetFileName($row.path))"
    Assert-EnginePackage ((Get-EnginePackageHash $file) -ceq $row.sha256) 'a compiled Release file has changed.'
}
$baseArgs=@{
    RepoRoot=(Join-Path $snapshot 'source-snapshot');PackageKind='Runtime';SteamBuildId=27110683
    ManagedDirectory=(Join-Path $paths.managed 'managed');NativeOutputDirectory=$paths.helper
    DoorstopOutput=$paths.engine;EngineKernelOutput=$paths.engine;PlaybackRuntimeOutput=$paths.playback
    OutputDirectory="$work/base"
}
$null=New-RuntimeDistribution @baseArgs
$pack=@{
    BuildDirectory=$paths.engine;ManagedBuildManifest=$managedPath;OperationBuildDirectory=$paths.helper
    OperationProfileProof="$work/operation-profile.json";OperationNativeProof="$($paths.mapped)/fixture-manifest.json"
    OperationManagedProof="$($paths.adoption)/fixture-result.json";TweenAdmissionProof="$($paths.admission)/fixture-manifest.json"
    TweenSourceProof="$($paths.sources)/fixture-manifest.json";TweenRetirementProof="$($paths.retirement)/fixture-manifest.json"
    TweenReferencesProof="$($paths.references)/fixture-manifest.json";OutputDirectory="$work/candidate"
    BasePackageDirectory="$work/base/package";BaseManifestPath="$work/base/package-manifest.json"
    OfflinePeDirectory=$game;Python=$python
}
Invoke-PreviewStep 'Pack-EngineTransportProductionCandidate.ps1' $pack
$delivery = @{
    CandidateDirectory="$work/candidate";OutputZip="$work/RizToolbox-LOCAL-0.4.0-Steam27110683.zip"
}
if ($PSBoundParameters.ContainsKey('LocalLibraryDirectory')) {
    $delivery.LocalLibraryDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($LocalLibraryDirectory)
}
Invoke-PreviewStep 'New-EngineTransportDelivery.ps1' $delivery
