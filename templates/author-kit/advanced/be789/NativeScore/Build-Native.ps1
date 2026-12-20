#requires -Version 5.1
# Build this sample only. Run in a VS x64 Developer PowerShell, or supply
# the <MSVC version>\bin\Hostx64\x64 directory explicitly.
[CmdletBinding()]
param([string]$CompilerDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$CompilerDirectory) {
    $CompilerDirectory = Split-Path -Parent (Get-Command cl.exe -CommandType Application -ErrorAction Stop).Source
}
$compiler = Join-Path $CompilerDirectory 'cl.exe'
$linker = Join-Path $CompilerDirectory 'link.exe'
$manifest = Join-Path $PSScriptRoot 'plugin.json'
$encoding = [Text.UTF8Encoding]::new($false)
$source = [IO.File]::ReadAllText($manifest)
$data = $source | ConvertFrom-Json
if ($data.nativeDependencies.Count -ne 1 -or $data.nativeDependencies[0].file -cne 'RizScore.dll' -or
    $data.nativeDependencies[0].sha256 -notmatch '^[a-fA-F0-9]{64}$') {
    throw 'This helper is only for the original RizScore.dll sample. Build custom projects separately.'
}
$object = Join-Path $PSScriptRoot 'obj\RizScore'
$native = Join-Path $PSScriptRoot 'native\win-x64'
foreach ($dir in @($object, $native)) { [void][IO.Directory]::CreateDirectory($dir) }
$dll = Join-Path $native 'RizScore.dll'
& $compiler /nologo /O2 /c "/Fo$object\RizScore.obj" "$PSScriptRoot\RizScore.cpp"
if ($LASTEXITCODE) { throw 'MSVC compilation failed.' }
& $linker /nologo /dll /machine:x64 /noentry /nodefaultlib "/out:$dll" "/implib:$object\RizScore.lib" "$object\RizScore.obj"
if ($LASTEXITCODE) { throw 'Use the Windows x64 C++ compiler and linker.' }
$hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
if ([IO.File]::ReadAllText($manifest) -cne $source) { throw 'plugin.json changed. The manifest was not updated.' }
$pattern = '("sha256"\s*:\s*")' + $data.nativeDependencies[0].sha256 + '"'
if ([regex]::Matches($source, $pattern).Count -ne 1) { throw 'Update the native digest in plugin.json manually.' }
[IO.File]::WriteAllText($manifest, [regex]::Replace($source, $pattern, '$'+'{1}'+$hash+'"'), $encoding)
Write-Output "RizScore.dll SHA-256 $hash"
