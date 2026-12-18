#requires -Version 7.2
[CmdletBinding()]
param([string]$VcVars = '')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')
$vc = Get-RizVcVarsPath -Path $VcVars
$repo = Split-Path -Parent $PSScriptRoot
$source = [IO.File]::ReadAllText((Join-Path $repo 'native/RizToolbox.EngineBootstrap/EngineTransportFirstInstall.cpp'))
$start = $source.IndexOf('U64 Address(const void* pointer)', [StringComparison]::Ordinal)
$end = $source.IndexOf('bool Record(U32 stage,', [StringComparison]::Ordinal)
if ($start -lt 0 -or $end -le $start) { throw 'Cannot locate the image name reader.' }

# Compile the same bounded reader with an instrumented VirtualQuery.
$work = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('riz-image-names-' + [guid]::NewGuid()))).FullName
[IO.File]::WriteAllText((Join-Path $work 'ImageNames.generated.h'), $source.Substring($start, $end - $start))
Copy-Item -LiteralPath (Join-Path $repo 'tests/native/EngineTransportImageNames.cpp') -Destination $work
[IO.File]::WriteAllLines((Join-Path $work 'test.cmd'), @(
    '@echo off', 'setlocal DisableDelayedExpansion', ('call "' + $vc + '" >nul'), 'if errorlevel 1 exit /b 1',
    'cl /nologo /std:c++17 /O2 /Oi /W4 /WX /EHsc EngineTransportImageNames.cpp',
    'if errorlevel 1 exit /b 1', 'EngineTransportImageNames.exe'))
$info = [Diagnostics.ProcessStartInfo]::new($env:ComSpec, '/d /v:off /c test.cmd')
$info.WorkingDirectory = $work
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$process = [Diagnostics.Process]::Start($info)
try {
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    Write-Output $stdout.GetAwaiter().GetResult()
    $details = $stderr.GetAwaiter().GetResult()
    if ($details) { Write-Warning $details }
    if ($process.ExitCode -ne 0) { throw "Image name checks failed with exit code $($process.ExitCode) in $work." }
} finally {
    $process.Dispose()
}
