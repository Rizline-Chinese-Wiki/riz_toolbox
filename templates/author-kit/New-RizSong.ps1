#requires -Version 7.2
<#
.SYNOPSIS
Check or import one LOCAL folder or song ZIP, prepare a new folder or make a game-root ZIP.
.DESCRIPTION
A ZIP may hold a flat song, a single song folder or the game-relative output of this tool.
A folder contains song.json, cover.png and the referenced chart files. Use -KeepBoth
during deployment to choose a new numbered ID instead of rejecting an existing name.
By default song.wav is read without changes. Pass -Audio to convert a local file
with FFmpeg. Nothing is written to the source. No destination means check only.
.EXAMPLE
./New-RizSong.ps1 -Source ./samples/LocalLibrary/Charts/tide-signal -Folder ./my-song
.EXAMPLE
./New-RizSong.ps1 ./my-song -Audio ./music.flac -ArchivePath ./my-song.zip
.EXAMPLE
./New-RizSong.ps1 ./my-song.zip -GameDirectory $game -KeepBoth
#>
[CmdletBinding(DefaultParameterSetName='Check')]
param(
    [Parameter(Mandatory,Position=0)][ValidateNotNullOrEmpty()][string]$Source,
    [ValidateNotNullOrEmpty()][string]$Id,
    [ValidateNotNullOrEmpty()][string]$Audio,
    [switch]$Mono,
    [Parameter(Mandatory,ParameterSetName='Folder')][ValidateNotNullOrEmpty()][string]$Folder,
    [Parameter(Mandatory,ParameterSetName='Zip')][ValidateNotNullOrEmpty()][string]$ArchivePath,
    [Parameter(Mandatory,ParameterSetName='Deploy')][ValidateNotNullOrEmpty()][string]$GameDirectory,
    [Parameter(ParameterSetName='Deploy')][switch]$KeepBoth,
    [switch]$Json
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$tool=Join-Path $PSScriptRoot 'tools/song-pack/RizToolbox.SongPack.dll'
if (!(Test-Path -LiteralPath $tool -PathType Leaf)) { throw 'Run New-RizSong.ps1 from the extracted author kit.' }
function Get-SongFilePath([string]$Path) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}
$arguments=@($tool,'--source',(Get-SongFilePath $Source))
if ($Id) { $arguments+=@('--id',$Id) }
if ($Audio) { $arguments+=@('--audio',(Get-SongFilePath $Audio)) }
if ($Mono) { $arguments+=@('--mono','true') }
if ($Folder) { $arguments+=@('--folder',(Get-SongFilePath $Folder)) }
if ($ArchivePath) { $arguments+=@('--archive',(Get-SongFilePath $ArchivePath)) }
if ($GameDirectory) { $arguments+=@('--game',(Get-SongFilePath $GameDirectory)) }
if ($KeepBoth) { $arguments+=@('--keep-both','true') }
$PSNativeCommandUseErrorActionPreference=$false
$result=& dotnet @arguments 2>&1
if ($LASTEXITCODE) { throw ($result -join [Environment]::NewLine) }
if ($Json) { $result } else { $result | ConvertFrom-Json }
