#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$SingleReturnHelper,
    [Parameter(Mandatory)][string]$PlaybackSourceHelper,
    [Parameter(Mandatory)][string]$Dobby,
    [string]$VcVars = 'C:/Program Files (x86)/Microsoft Visual Studio/2019/BuildTools/VC/Auxiliary/Build/vcvars64.bat'
)
$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$nativeArguments = @($SingleReturnHelper, $PlaybackSourceHelper, $Dobby) | ForEach-Object {
    $item = Get-Item -LiteralPath $_
    if ($item.PSIsContainer) { throw 'Each dependency must be a local DLL file.' }
    $item.FullName
}
$nativeBuild = Join-Path $repo 'native/RizToolbox.PlaybackStockFixture/Build-UnityBackingFixture.ps1'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use an empty, newly named output directory.' }
$fixtureBuild = Join-Path $output 'native'
& $nativeBuild -OutputDirectory $fixtureBuild -VcVars $VcVars -LateDestination
$fixture = Join-Path $fixtureBuild 'RizToolbox.PlaybackStockFixture.dll'
$fixtureHash = (Get-FileHash -LiteralPath $fixture -Algorithm SHA256).Hash.ToLowerInvariant()
[ordered]@{
    fixture = 'owned-unity-backing-late-destination'
    fixturePeSha256 = $fixtureHash
    playbackSourceHelperSha256 = (Get-FileHash -LiteralPath $nativeArguments[1] -Algorithm SHA256).Hash.ToLowerInvariant()
    managedRuntime = 'isolated fixture build with dedicated PE hash and caller RVA'
    productionAdmission = $false
    gameExecuted = $false
} | ConvertTo-Json -Compress

# The alternate fixture has the same entries. The resource consumer uses the
# official wrapper layout, so its SetClip return has its own fixed RVA.
$exports = Get-Content -LiteralPath (Join-Path $fixtureBuild 'RizToolbox.PlaybackStockFixture.exports.txt') -Raw
if ($exports -notmatch '(?m)\b00004237\s+StockStartClipReturned\s*=') {
    throw 'The source layout changed. Audit the exact fixture caller before updating its fixed RVA.'
}

# Only the isolated test build uses this exact fixture PE hash and caller RVA.
$runtime = Join-Path $repo 'src/RizToolbox.Runtime/Hooks'
function FreezeTestSource([string]$Name, [string]$Original, [string]$Replacement) {
    $source = Get-Content -LiteralPath (Join-Path $runtime $Name) -Raw
    if ([regex]::Matches($source, [regex]::Escape($Original)).Count -ne 1) {
        throw "The fixed test-only input differed in $Name."
    }
    $path = Join-Path $output $Name
    [IO.File]::WriteAllText($path, $source.Replace($Original, $Replacement))
    return [Security.SecurityElement]::Escape($path)
}
$targetsSource = FreezeTestSource 'PlaybackSourceGroupTargets.cs' '22c3527d3a0be10ec1b5681f70855e0690c6396b7738533bbd62e841bae35c87' $fixtureHash
$groupSource = FreezeTestSource 'ExactHookBroker.Playback.Group.cs' 'lowerPitchFixture ? 0x4257 : 0x41a7' 'lowerPitchFixture ? 0x4257 : 0x4237'
$buildTargets = Join-Path $output 'FixtureOnly.targets'
$projectTargets = @'
<Project>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'RizToolbox.Runtime'">
        <Compile Remove="Hooks/PlaybackSourceGroupTargets.cs;Hooks/ExactHookBroker.Playback.Group.cs" />
        <Compile Include="{0};{1}" />
    </ItemGroup>
</Project>
'@
($projectTargets -f $targetsSource, $groupSource) | Set-Content -LiteralPath $buildTargets

$artifacts = Join-Path $output 'managed'
$project = Join-Path $PSScriptRoot 'RizToolbox.PlaybackStartInitialization.Tests.csproj'
dotnet build $project -c Release --artifacts-path $artifacts "-p:CustomAfterMicrosoftCommonTargets=$buildTargets"
if ($LASTEXITCODE -ne 0) { throw 'The isolated managed fixture build failed.' }
$assembly = Join-Path $artifacts 'bin/RizToolbox.PlaybackStartInitialization.Tests/release/RizToolbox.Gameplay.Tests.dll'
dotnet $assembly unity-backing-late-destination-initializer-complete $fixture @nativeArguments
if ($LASTEXITCODE -ne 0) { throw 'The integrated late destination fixture failed.' }
