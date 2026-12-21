#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Cli,
      [Parameter(Mandatory)][string]$ModZip,
      [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest

function Read-PackageReport([string]$Path, [string]$Rejection) {
    # CI treats a nonzero native exit as terminating. Check the exact code AND
    # the structured reason here, without changing the caller's error policy.
    $PSNativeCommandUseErrorActionPreference=$false
    $lines=@(& dotnet $Cli doctor --package $Path --json 2>&1)
    $exit=$LASTEXITCODE
    $body=$lines -join [Environment]::NewLine
    $report=$body | ConvertFrom-Json
    if ($report.schemaVersion -ne 1) {throw "Unexpected doctor schema. $body"}
    if ($Rejection) {
        if ($exit -ne 1 -or $report.status -cne 'rejected' -or !$report.error.Contains($Rejection)) {
            throw "Unexpected doctor rejection ($exit). $body"
        }
        return
    }
    if ($exit -ne 0 -or $report.status -cne 'checked' -or $report.scope -cne 'offline' -or
        $report.installedDependenciesChecked -ne $false -or $report.pluginCodeExecuted -ne $false -or
        $report.target -cne 'steam-27110683' -or $report.sdkVersion -cne '1.8.0') {
        throw "Unexpected doctor result ($exit). $body"
    }
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        if ($report.sourceKind -cne 'zip' -or $report.archiveSha256 -ne (Get-FileHash -LiteralPath $Path).Hash) {
            throw "Archive fingerprint mismatch. $body"
        }
    } elseif ($report.sourceKind -cne 'folder') { throw "Expected an extracted mod. $body" }
    return $report
}

$prior=$env:RIZ_GAME
$out=Join-Path $OutputDirectory 'package-doctor'
if (Test-Path -LiteralPath $out) {throw 'Use a fresh package test directory.'}
try {
    $env:RIZ_GAME=Join-Path $out 'absent-game'
    $zip=Read-PackageReport $ModZip
    [IO.Compression.ZipFile]::ExtractToDirectory($ModZip,$out)
    $folder=Join-Path $out 'studio.timing'
    $dir=Read-PackageReport $folder
    foreach ($mod in @($zip,$dir)) {
        if ($mod.kind -cne 'mod' -or $mod.id -cne 'studio.timing' -or $mod.version -cne '0.1.0' -or
            $mod.entryType -cne 'TimingDemo.Plugin' -or !$mod.reloadable -or $mod.files.Count -ne 2 -or
            ($mod.requiredCapabilities -join ',') -cne 'riz.runs,riz.ui.windows') {throw 'Unexpected mod details.'}
        foreach ($file in $mod.files) {
            if ($file.sha256 -ne (Get-FileHash -LiteralPath "$folder/$($file.path)").Hash) {throw 'Wrong mod file hash.'}
        }
    }
    $path=Join-Path $folder 'plugin.json'
    $original=[IO.File]::ReadAllText($path)
    [IO.File]::WriteAllText($path,$original.Replace('1.8.0','9.0.0').Replace('2.0.0','10.0.0'))
    $bad=Join-Path $OutputDirectory 'incompatible.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($out,$bad)
    Read-PackageReport $bad 'does not support SDK'
    [IO.File]::WriteAllText($path,'{"runtime":"bepinex-il2cpp-6.0.0-be.789"}')
    $developer=Join-Path $OutputDirectory 'developer.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($out,$developer)
    Read-PackageReport $developer 'be.789 离线开发包'
    [IO.File]::WriteAllText($path,$original.Replace('riz.runs','riz.unknown'))
    Read-PackageReport $folder 'riz.unknown'
    [IO.File]::WriteAllText($path,$original.Replace('studio.timing','wrong.id'))
    Read-PackageReport $folder 'Reloadable mods require'
    $wrongId=$original | ConvertFrom-Json
    $wrongId.id='wrong.id'
    $wrongId.reloadable=$false
    $wrongId | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path -Encoding utf8
    Read-PackageReport $folder '模组目录名'
    $manifest=$original | ConvertFrom-Json -AsHashtable
    $manifest.optionalCapabilities=@('riz.unknown')
    $manifest.dependencies=@(@{id='studio.core';minVersion='1.2.3'})
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $path -Encoding utf8
    $notes=Read-PackageReport $folder
    if (($notes.capabilityNotes -join ' ') -notmatch 'riz\.unknown' -or $notes.dependencies[0].id -cne 'studio.core' -or
        $notes.dependencies[0].minVersion -cne '1.2.3') {throw 'Missing optional capability or dependency.'}
    [IO.File]::WriteAllText($path,$original)
    [IO.File]::WriteAllText("$out/other.txt",'not part of studio.timing')
    $mixed=Join-Path $OutputDirectory 'mixed.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($out,$mixed)
    Read-PackageReport $mixed '只接受一个普通模组目录'
    $song=Read-PackageReport "$OutputDirectory/packs/my-song.zip"
    $theme=Read-PackageReport "$OutputDirectory/packs/night-sky.zip"
    if ($song.kind -cne 'song' -or $song.id -cne 'my-song' -or $theme.kind -cne 'theme' -or $theme.id -cne 'night-sky') {
        throw 'Wrong Player content type or ID.'
    }
    if (Test-Path -LiteralPath $env:RIZ_GAME) {throw 'Offline checks touched a game installation.'}
    Write-Output 'PASS Creator package doctor, Player ZIP rules, extracted mod, hashes, SDK, capabilities, song and theme'
} finally { $env:RIZ_GAME=$prior }
