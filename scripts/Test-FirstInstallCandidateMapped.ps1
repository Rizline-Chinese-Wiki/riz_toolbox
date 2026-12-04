#requires -Version 7.2
<#
.SYNOPSIS
Validates the Steam 27110683 candidate with a read-only mapped image.
.DESCRIPTION
Use an output of Build-JudgeContext.ps1 as HelperDirectory. The standalone
checker links the candidate object from that build. It loads the ordinary
JudgeContext DLL only to verify that its publication state stays unstarted.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HelperDirectory,
    [Parameter(Mandatory)][string]$GameAssemblyPath,
    [Parameter(Mandatory)][string]$OtherGameAssemblyPath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$VcVars = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')
if (-not $VcVars) { $VcVars = Get-RizVcVarsPath }
$repoRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repoRoot 'native/RizToolbox.JudgeContext/fixture/FirstInstallCandidateMappedFixture.cpp'
$nativeDirectory = [IO.Path]::GetFullPath($HelperDirectory)
$obj = Join-Path $nativeDirectory 'FirstInstallCandidate27110683.obj'
$helper = Join-Path $nativeDirectory 'RizToolbox.JudgeContext.dll'
$manifestPath = Join-Path $nativeDirectory 'native-manifest.json'
$game = [IO.Path]::GetFullPath($GameAssemblyPath)
$other = [IO.Path]::GetFullPath($OtherGameAssemblyPath)
$output = [IO.Path]::GetFullPath($OutputDirectory)

function FileDigest([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
if (@($VcVars, $output, $obj, $source) | Where-Object { $_ -match '[\r\n"%&|<>^]' }) {
    throw 'Build paths contain unsupported cmd metacharacters.'
}
if (Test-Path -LiteralPath $output) { throw 'Use a fresh mapped candidate output directory.' }
$build = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($build.passed -ne $true -or $build.inputHashesUnchanged -ne $true) { throw 'The JudgeContext build did not pass.' }
foreach ($id in @($obj, $helper)) {
    $manifestRow = @($build.files | Where-Object { $_.path -eq $id })
    if ($manifestRow.Count -ne 1 -or $manifestRow[0].sha256 -cne (FileDigest $id)) {
        throw "Compilation output differs from the JudgeContext manifest at $id"
    }
}
$fixtureSource = @($build.sources | Where-Object { $_.path -eq $source })
if ($fixtureSource.Count -ne 1 -or $fixtureSource[0].sha256 -cne (FileDigest $source)) {
    throw 'Fixture source differs from the JudgeContext build inputs.'
}

$beforeGame = FileDigest $game
$beforeOther = FileDigest $other
New-Item -ItemType Directory -Path $output | Out-Null
$fixture = Join-Path $output 'FirstInstallCandidateMapped.Fixture.exe'
$cmdPath = Join-Path $output 'build-candidate-fixture.cmd'
$commands = @(
    '@echo off', "call `"$VcVars`" >nul", 'if errorlevel 1 exit /b 1',
    "cl /nologo /std:c++17 /O2 /W4 /WX /EHa /MD /guard:cf /Fo`"$output\Fixture.obj`" `"$source`" `"$obj`" bcrypt.lib /link /OUT:`"$fixture`" /INCREMENTAL:NO /DYNAMICBASE /NXCOMPAT /CETCOMPAT /GUARD:CF",
    'if errorlevel 1 exit /b 1'
)
[IO.File]::WriteAllLines($cmdPath, $commands, [Text.UTF8Encoding]::new($false))
& $env:ComSpec /d /c $cmdPath 2>&1 | Tee-Object -FilePath (Join-Path $output 'build.log')
if ($LASTEXITCODE -ne 0) { throw "Mapped candidate fixture build failed: $LASTEXITCODE" }

$unknown = Join-Path $output 'same-size-unknown.bin'
$file = [IO.File]::Open($unknown, 'CreateNew', 'Write', 'None')
try { $file.SetLength((Get-Item -LiteralPath $game).Length) } finally { $file.Dispose() }

try {
    $resultLines = & $fixture $helper $game $other $unknown
    $fixtureExit = $LASTEXITCODE
} finally {
    Remove-Item -LiteralPath $unknown
}
$fixtureJson = $resultLines -join "`n"
[IO.File]::WriteAllText((Join-Path $output 'fixture-result.json'), $fixtureJson + "`n", [Text.UTF8Encoding]::new($false))
$fixtureResult = $fixtureJson | ConvertFrom-Json
$unchanged = (FileDigest $game) -ceq $beforeGame -and (FileDigest $other) -ceq $beforeOther
$passed = $fixtureExit -eq 0 -and $fixtureResult.passed -eq $true -and $fixtureResult.productionReady -eq $false -and $unchanged
$summary = [ordered]@{
    schemaVersion = 1
    kind = 'first-install-candidate-mapped-read-only'
    passed = $passed
    gameAssemblySha256 = $beforeGame
    otherGameAssemblySha256 = $beforeOther
    nativeBuildManifestSha256 = FileDigest $manifestPath
    fixtureSourceSha256 = $fixtureSource[0].sha256
    candidateObjectSha256 = FileDigest $obj
    judgeContextSha256 = FileDigest $helper
    fixtureSha256 = FileDigest $fixture
    sourceImagesUnchanged = $unchanged
    fixtureExitCode = $fixtureExit
    result = $fixtureResult
}
$summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output 'candidate-mapped-evidence.json') -Encoding utf8
if (-not $passed) { throw "Mapped candidate validation failed: $fixtureJson" }
Write-Output "Mapped candidate validated without publication. Evidence: $output"
