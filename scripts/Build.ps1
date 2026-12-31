#requires -Version 7.2
[CmdletBinding(PositionalBinding=$false)]
param([switch]$SkipTests, [switch]$IncludeRetiredSeek, [string]$NativeOutputDirectory, [string]$ValidationGameAssemblyPath,
    [ValidateNotNullOrEmpty()][ValidateSet('Runtime','Basic','Author','Validation')][string[]]$PackageKind = @('Runtime'),
    [string]$DistributionOutputDirectory,
    [string[]]$BasicPluginIds = @(),
    [string]$Steam27110683GameAssembly,
    [switch]$Steam27110683Profile,
    [switch]$EngineTransport,
    [string]$EngineTransportProfileSource = '',
    [string]$EngineProductionProfileSource = '')
$ErrorActionPreference = 'Stop'
if ($SkipTests -and $IncludeRetiredSeek) { throw 'Select either -SkipTests or -IncludeRetiredSeek.' }
if ($Steam27110683GameAssembly -and $Steam27110683Profile) { throw 'Select exactly one input mode for Steam 27110683.' }
$target27110683 = $Steam27110683Profile -or $Steam27110683GameAssembly
if ($target27110683 -and ($EngineTransport -or $EngineTransportProfileSource -or $EngineProductionProfileSource)) {
    throw 'Steam 27110683 currently builds the ordinary host distribution. The engine transport requires its own matched release profile.'
}
$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'PackageDistribution.Common.ps1')
Assert-DistributionBasicPluginIds $BasicPluginIds
if (-not $DistributionOutputDirectory) { $DistributionOutputDirectory = Join-Path $repoRoot 'artifacts' }
$DistributionOutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DistributionOutputDirectory)
Assert-DistributionPathWithoutLinks $DistributionOutputDirectory
$initializationFixtureBefore = [Environment]::GetEnvironmentVariable('RIZ_INITIALIZATION_ABI_FIXTURE')
$initializationDobbyBefore = [Environment]::GetEnvironmentVariable('RIZ_INITIALIZATION_ABI_DOBBY')
$initializationHelperBefore = [Environment]::GetEnvironmentVariable('RIZ_INITIALIZATION_CONTEXT_HELPER')
$playbackOwnedBefore = [Environment]::GetEnvironmentVariable('RIZ_PLAYBACK_OWNED_FIXTURE')
Push-Location $repoRoot
try {
    . (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')
    if (-not $SkipTests) { $null = Assert-RizPythonModules }
    & (Join-Path $PSScriptRoot 'Prepare-Dependencies.ps1')
    if (-not $NativeOutputDirectory) {
        $NativeOutputDirectory = Join-Path $DistributionOutputDirectory 'native-judge-context'
        if (Test-Path -LiteralPath $NativeOutputDirectory) { $NativeOutputDirectory += '-' + [Guid]::NewGuid().ToString('N') }
    }
    $nativeInputs = @{}
    if ($Steam27110683Profile) { $nativeInputs.Steam27110683Profile = $true }
    if ($Steam27110683GameAssembly) { $nativeInputs.Steam27110683GameAssembly = $Steam27110683GameAssembly }
    & (Join-Path $PSScriptRoot 'Build-JudgeContext.ps1') -OutputDirectory $NativeOutputDirectory -SkipFixture:($SkipTests -and 'Validation' -notin $PackageKind) -DobbyPath (Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll') @nativeInputs
    $engineKernelOutput = Join-Path $NativeOutputDirectory 'engine-node-kernel'
    & (Join-Path $PSScriptRoot 'Build-EngineNodeKernel.ps1') -OutputDirectory $engineKernelOutput -SkipEntryFixture:($SkipTests -and 'Validation' -notin $PackageKind)
    $playbackRuntimeOutput = Join-Path $NativeOutputDirectory 'playback-runtime'
    & (Join-Path $PSScriptRoot 'Build-PlaybackRuntime.ps1') -OutputDirectory $playbackRuntimeOutput
    $doorstopOutput = Join-Path $NativeOutputDirectory 'doorstop'
    if ($EngineTransport) {
        & (Join-Path $PSScriptRoot 'Build-Doorstop.ps1') -OutputDirectory $doorstopOutput -FixedSystemWinHttp -EngineTransport
    } else {
        & (Join-Path $PSScriptRoot 'Build-Doorstop.ps1') -OutputDirectory $doorstopOutput
    }
    if (-not $SkipTests) {
        $playbackOwnedOutput = Join-Path $NativeOutputDirectory 'playback-owned-fixture'
        & (Join-Path $PSScriptRoot 'Build-PlaybackOwnedFixture.ps1') -OutputDirectory $playbackOwnedOutput
        $env:RIZ_PLAYBACK_OWNED_FIXTURE = Join-Path $playbackOwnedOutput 'RizToolbox.PlaybackOwnedFixture.dll'
        & (Join-Path $PSScriptRoot 'Test-DoorstopInitNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'doorstop-init')
        & (Join-Path $PSScriptRoot 'Test-InitializationContextNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'initialization-context') -HelperDirectory $NativeOutputDirectory -SkipHelperBuild -DobbyPath (Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll')
        & (Join-Path $PSScriptRoot 'Test-EventMidContextNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'event-mid-context') -HelperDirectory $NativeOutputDirectory
        & (Join-Path $PSScriptRoot 'Test-VoidAdmissionNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'void-admission') -HelperDirectory $NativeOutputDirectory
        & (Join-Path $PSScriptRoot 'Test-BootstrapVoidNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'bootstrap-void') -HelperDirectory $NativeOutputDirectory
        & (Join-Path $PSScriptRoot 'Test-ListenerContextNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'listener-context') -HelperDirectory $NativeOutputDirectory
        $operationOutput = Join-Path $NativeOutputDirectory 'operation-fixture'
        & (Join-Path $PSScriptRoot 'Build-OperationFixture.ps1') -OutputDirectory $operationOutput
        & (Join-Path $PSScriptRoot 'Test-OperationFixture.ps1') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationOutput 'OperationContext.Fixture.exe') -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-native')
        $operationDobbyOutput = Join-Path $NativeOutputDirectory 'operation-dobby-fixture'
        & (Join-Path $PSScriptRoot 'Build-OperationDobbyFixture.ps1') -OutputDirectory $operationDobbyOutput
        & (Join-Path $PSScriptRoot 'Test-OperationDobby.ps1') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationDobbyOutput 'OperationDobby.Fixture.exe') -DobbyPath (Join-Path $repoRoot '.tools/bepinex-789/BepInEx/core/dobby.dll') -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-dobby')
        $operationBootstrapOutput = Join-Path $NativeOutputDirectory 'operation-bootstrap-fixture'
        & (Join-Path $PSScriptRoot 'Build-OperationBootstrapFixture.ps1') -OutputDirectory $operationBootstrapOutput
        & (Join-Path $PSScriptRoot 'Test-OperationBootstrapNative.ps1') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationBootstrapOutput 'OperationBootstrap.Fixture.exe') -DobbyPath (Join-Path $repoRoot '.tools/bepinex-789/BepInEx/core/dobby.dll') -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-bootstrap-native')
        $engineNodeOutput = Join-Path $NativeOutputDirectory 'engine-node-fixture'
        & (Join-Path $PSScriptRoot 'Build-EngineNodeFixture.ps1') -OutputDirectory $engineNodeOutput
        & (Join-Path $PSScriptRoot 'Test-EngineNodeNative.ps1') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $engineNodeOutput 'EngineNode.Fixture.exe') -ManagedFixturePath (Join-Path $engineNodeOutput 'RizToolbox.EngineNodeManagedFixture.dll') -DobbyPath (Join-Path $repoRoot '.tools/bepinex-789/BepInEx/core/dobby.dll') -OutputDirectory (Join-Path $NativeOutputDirectory 'engine-node-native')
        $earlyLoaderOutput = Join-Path $NativeOutputDirectory 'early-loader-fixture'
        & (Join-Path $PSScriptRoot 'Build-EarlyLoaderFixture.ps1') -HelperDirectory $NativeOutputDirectory -OutputDirectory $earlyLoaderOutput
        & (Join-Path $PSScriptRoot 'Test-EarlyLoaderFixture.ps1') -BinaryDirectory $earlyLoaderOutput -ExpectedManifestPath (Join-Path $earlyLoaderOutput 'fixture-build-manifest.json') -OutputDirectory (Join-Path $NativeOutputDirectory 'early-loader-cases')
        & (Join-Path $PSScriptRoot 'Test-RuntimeInvokeNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'runtime-invoke') -HelperDirectory $NativeOutputDirectory
        & (Join-Path $PSScriptRoot 'Test-FirstInstallRejectedNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'first-install-rejected') -HelperDirectory $NativeOutputDirectory
        if ($ValidationGameAssemblyPath) {
            & (Join-Path $PSScriptRoot 'Test-FirstInstallMappedNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'first-install-mapped') -HelperDirectory $NativeOutputDirectory -GameAssemblyPath $ValidationGameAssemblyPath -DobbyPath (Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll')
            & (Join-Path $PSScriptRoot 'Test-FirstInstallUnknownNative.ps1') -OutputDirectory (Join-Path $NativeOutputDirectory 'first-install-unknown') -HelperDirectory $NativeOutputDirectory -GameAssemblyPath $ValidationGameAssemblyPath -DobbyPath (Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll')
        }
        $initializationOutput = Join-Path $NativeOutputDirectory 'initialization-abi'
        & (Join-Path $PSScriptRoot 'Build-InitializationAbiFixture.ps1') -OutputDirectory $initializationOutput
        $listenerManagedOutput = Join-Path $NativeOutputDirectory 'listener-managed-fixture'
        & (Join-Path $PSScriptRoot 'Build-ListenerManagedFixture.ps1') -OutputDirectory $listenerManagedOutput
        $env:RIZ_INITIALIZATION_ABI_FIXTURE = Join-Path $initializationOutput 'RizToolbox.InitializationAbiFixture.dll'
        $env:RIZ_INITIALIZATION_ABI_DOBBY = Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll'
        $env:RIZ_INITIALIZATION_CONTEXT_HELPER = Join-Path $NativeOutputDirectory 'RizToolbox.JudgeContext.dll'
    }
    $buildExtraArgs = @('-m:1', '-p:UseSharedCompilation=false', '-p:BuildInParallel=false', '--disable-build-servers')
    if ($EngineTransportProfileSource) { $buildExtraArgs += "-p:RizEngineTransportProfileSource=$EngineTransportProfileSource" }
    if ($EngineProductionProfileSource) { $buildExtraArgs += "-p:RizEngineProductionProfileSource=$EngineProductionProfileSource" }
    dotnet build 'src\RizToolbox.Loader\RizToolbox.Loader.csproj' -c Release --verbosity minimal @buildExtraArgs
    if ($LASTEXITCODE -ne 0) { throw 'Loader build failed.' }
    dotnet build 'examples\RizToolbox.Examples\RizToolbox.Examples.csproj' -c Release --verbosity minimal -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Example packages build failed.' }
    dotnet build 'examples\RizToolbox.BasicPlugins\RizToolbox.BasicPlugins.csproj' -c Release --verbosity minimal -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Basic plugins build failed.' }
    if (-not $SkipTests) {
        dotnet run --project 'tests\RizToolbox.RuntimeConfiguration.Tests\RizToolbox.RuntimeConfiguration.Tests.csproj' -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Runtime configuration tests failed.' }
        dotnet build 'tests\RizToolbox.Loader.Tests\RizToolbox.Loader.Tests.csproj' -c Release --verbosity minimal -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Loader host test build failed.' }
        & (Join-Path $repoRoot 'tests/RizToolbox.Loader.Tests/bin/Release/net8.0/RizToolbox.Loader.Tests.exe')
        if ($LASTEXITCODE -ne 0) { throw 'Loader host tests failed.' }
        dotnet run --project 'tests\RizToolbox.Core.Tests\RizToolbox.Core.Tests.csproj' -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
        dotnet run --project 'tests\RizToolbox.Adapter.Tests\RizToolbox.Adapter.Tests.csproj' -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Adapter tests failed.' }
        dotnet run --project 'tests\RizToolbox.Hosting.Tests\RizToolbox.Hosting.Tests.csproj' -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Plugin package tests failed.' }
        dotnet build 'tests\RizToolbox.BasicPlugins.Tests\RizToolbox.BasicPlugins.Tests.csproj' -c Release --verbosity minimal -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Basic plugin lifecycle test build failed.' }
        & dotnet (Join-Path $repoRoot 'tests/RizToolbox.BasicPlugins.Tests/bin/Release/net8.0/RizToolbox.BasicPlugins.Tests.dll')
        if ($LASTEXITCODE -ne 0) { throw 'Basic plugin lifecycle tests failed.' }
        dotnet run --project 'tests\RizToolbox.Game.Tests\RizToolbox.Game.Tests.csproj' -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw 'Game state and profile tests failed.' }
        # Runtime includes the exact Unity backing metadata/lifetime observation cases.
        # Full native backing/Start/SDK checks require the separately pinned owned fixture.
        foreach ($project in @('Runtime','Sdk','Scope','Diagnostics','PackageLifecycle','Module','Mutation','Data','Storage','Services','GameResources','GameAppearance','GameCamera','Hooks','Gameplay','GameplaySourceGeneration','Settings','Visual','Performance','AudioContent','UiInput','RunModification','Judgements','SingleEvent','ProbeControl')) {
            if ($project -eq 'Judgements') {
                $playerChecks = 'tests/RizToolbox.Judgements.Tests/RizToolbox.Judgements.Tests.csproj'
                dotnet run --project $playerChecks -c Release -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
                if ($LASTEXITCODE -ne 0) { throw 'Judgements checks against the Player assembly failed.' }

                # The isolated Seek fixtures are expensive and do not ship in Player.
                if (-not $IncludeRetiredSeek) { continue }
                $archive = Join-Path $repoRoot 'tests/RizToolbox.Judgements.Tests/RetiredSeek'
                $judgementsProject = Join-Path $archive 'RizToolbox.RetiredSeek.Tests.csproj'
                dotnet build $judgementsProject -c Release --verbosity minimal -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
                if ($LASTEXITCODE -ne 0) { throw 'Historical Seek test assembly build failed.' }
                $judgementsAssembly = Join-Path $archive 'bin/Release/net8.0/RizToolbox.RetiredSeek.Tests.dll'
                if (-not (Test-Path -LiteralPath $judgementsAssembly -PathType Leaf)) { throw 'Missing historical Seek test assembly.' }
                # The test registry owns the group order and sizes. Do not freeze counts here.
                $listing = & dotnet $judgementsAssembly '--list-build-cases'
                if ($LASTEXITCODE -ne 0) { throw 'Could not list historical Seek checks.' }
                $batches = ConvertFrom-Json -InputObject ($listing -join [Environment]::NewLine) -NoEnumerate -ErrorAction Stop
                if (!$batches.Count) { throw 'The historical Seek registry is empty.' }
                foreach ($caseArgs in $batches) {
                    & dotnet $judgementsAssembly @caseArgs
                    if ($LASTEXITCODE -ne 0) { throw "Historical Seek check $caseArgs failed with exit code $LASTEXITCODE." }
                }
            } else {
                dotnet run --project "tests\RizToolbox.$project.Tests\RizToolbox.$project.Tests.csproj" -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false --disable-build-servers
                if ($LASTEXITCODE -ne 0) { throw "$project foundation tests failed." }
            }
            if ($project -eq 'Runtime') {
                & (Join-Path $PSScriptRoot 'Test-RuntimeTickAdmission.ps1') -NativeOnly `
                    -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') `
                    -HelperPath $env:RIZ_INITIALIZATION_CONTEXT_HELPER
                & (Join-Path $PSScriptRoot 'Test-AdoptedBrokerManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath $env:RIZ_INITIALIZATION_ABI_FIXTURE -DobbyPath $env:RIZ_INITIALIZATION_ABI_DOBBY -OutputDirectory (Join-Path $NativeOutputDirectory 'adopted-broker-managed')
                & (Join-Path $PSScriptRoot 'Test-ListenerManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $listenerManagedOutput 'RizToolbox.ListenerManagedFixture.dll') -DobbyPath $env:RIZ_INITIALIZATION_ABI_DOBBY -OutputDirectory (Join-Path $NativeOutputDirectory 'listener-managed')
                & (Join-Path $PSScriptRoot 'Test-OperationManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationOutput 'RizToolbox.OperationManagedFixture.dll') -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-managed')
                & (Join-Path $PSScriptRoot 'Test-OperationBootstrapManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationOutput 'RizToolbox.OperationManagedFixture.dll') -DobbyPath $env:RIZ_INITIALIZATION_ABI_DOBBY -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-bootstrap-managed')
                & (Join-Path $PSScriptRoot 'Test-EngineNodeManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $engineNodeOutput 'RizToolbox.EngineNodeManagedFixture.dll') -DobbyPath $env:RIZ_INITIALIZATION_ABI_DOBBY -OutputDirectory (Join-Path $NativeOutputDirectory 'engine-node-managed')
                # The frozen Oct-25 kernel gate inspects the canonical base-context
                # kernel (8 exports, two system imports). The production kernel now
                # bundles the inline/scheduler/wait contexts, so build the canonical
                # composition explicitly for that gate.
                $canonicalKernelOutput = Join-Path $NativeOutputDirectory 'engine-node-kernel-canonical'
                & (Join-Path $PSScriptRoot 'Build-EngineCanonicalKernel.ps1') -OutputDirectory $canonicalKernelOutput
                & (Join-Path $PSScriptRoot 'Test-EngineNodeKernel.ps1') -HelperPath (Join-Path $canonicalKernelOutput 'RizToolbox.EngineNodeKernel.dll') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -FixturePath (Join-Path $engineNodeOutput 'EngineNode.Fixture.exe') -ManagedFixturePath (Join-Path $engineNodeOutput 'RizToolbox.EngineNodeManagedFixture.dll') -DobbyPath $env:RIZ_INITIALIZATION_ABI_DOBBY -OutputDirectory (Join-Path $NativeOutputDirectory 'engine-node-kernel-cases')
                & (Join-Path $PSScriptRoot 'Test-OperationLedger.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -HelperDirectory $NativeOutputDirectory -FixturePath (Join-Path $operationOutput 'RizToolbox.OperationManagedFixture.dll') -OutputDirectory (Join-Path $NativeOutputDirectory 'operation-ledger')
            }
            if ($project -eq 'Runtime' -and $ValidationGameAssemblyPath) {
                & (Join-Path $PSScriptRoot 'Test-FirstInstallManaged.ps1') -ManagedAssemblyPath (Join-Path $repoRoot 'tests/RizToolbox.Runtime.Tests/bin/Release/net8.0/RizToolbox.Runtime.Tests.dll') -GameAssemblyPath $ValidationGameAssemblyPath -DobbyPath (Join-Path $repoRoot '.tools\bepinex-789\BepInEx\core\dobby.dll') -HelperDirectory $NativeOutputDirectory -OutputDirectory (Join-Path $NativeOutputDirectory 'first-install-managed')
            }
        }
    }
    $sdkDirectory = Join-Path $DistributionOutputDirectory 'sdk'
    & (Join-Path $PSScriptRoot 'Pack-Sdk.ps1') -SkipBuild -OutputDirectory $sdkDirectory
    if (-not $SkipTests) { & (Join-Path $PSScriptRoot 'Test-SdkDistribution.ps1') -SkipPack -FeedDirectory $sdkDirectory }
    $distributionInputs = @{
        RepoRoot = $repoRoot
        NativeOutputDirectory = $NativeOutputDirectory
        DoorstopOutput = $doorstopOutput
        EngineKernelOutput = $engineKernelOutput
        PlaybackRuntimeOutput = $playbackRuntimeOutput
        OutputDirectory = $DistributionOutputDirectory
        SdkDirectory = $sdkDirectory
        BasicPluginIds = $BasicPluginIds
    }
    if ($target27110683) { $distributionInputs.SteamBuildId = 27110683 }
    foreach ($kind in ($PackageKind | Select-Object -Unique)) {
        if ($kind -eq 'Basic') {
            # The installer treats Basic as a Runtime with all three ordinary plugins selected.
            $basicInputs = $distributionInputs.Clone()
            $basicInputs.OutputDirectory = Join-Path $DistributionOutputDirectory 'basic'
            $basicInputs.BasicPluginIds = @(Get-DistributionBasicPluginIds)
            $distribution = New-RuntimeDistribution -PackageKind Runtime @basicInputs
            $label = 'Basic'
        } else {
            $distribution = New-RuntimeDistribution -PackageKind $kind @distributionInputs
            $label = $distribution.PackageKind
        }
        Write-Output "$label package (preview/unverified): $($distribution.PackageRoot)"
        Write-Output "Package manifest: $($distribution.ManifestPath)"
    }
} finally {
    [Environment]::SetEnvironmentVariable('RIZ_INITIALIZATION_ABI_FIXTURE', $initializationFixtureBefore)
    [Environment]::SetEnvironmentVariable('RIZ_INITIALIZATION_ABI_DOBBY', $initializationDobbyBefore)
    [Environment]::SetEnvironmentVariable('RIZ_INITIALIZATION_CONTEXT_HELPER', $initializationHelperBefore)
    [Environment]::SetEnvironmentVariable('RIZ_PLAYBACK_OWNED_FIXTURE', $playbackOwnedBefore)
    Pop-Location
}
