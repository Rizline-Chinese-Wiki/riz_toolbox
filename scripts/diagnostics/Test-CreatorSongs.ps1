#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory,
      [switch]$WithFFmpeg)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$cli="$kit/tools/creator/riz.dll"
$song="$out/my-song"
if (Test-Path -LiteralPath $song) {throw 'Use a fresh song project directory.'}
function Invoke-SongCommand([string[]]$Options,[string]$Reject) {
    $PSNativeCommandUseErrorActionPreference=$false
    $log=@(& dotnet $cli @Options 2>&1)
    $code=$LASTEXITCODE
    $message=$log -join [Environment]::NewLine
    if ($Reject) {
        if ($code -eq 0 -or $message -notmatch $Reject) {throw "Unexpected rejection for $Options. $message"}
    } elseif ($code -ne 0) {throw "Creator failed for $Options. $message"}
    elseif ($Options[0] -ne 'new') {return ($message | ConvertFrom-Json)}
}
function Get-SourceHashes([string]$Folder) {
    (@(Get-ChildItem -LiteralPath $Folder -File | Sort-Object Name | ForEach-Object {
        $_.Name + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    })) -join '|'
}
function Test-SongArchive([string]$Archive,[string]$Folder) {
    $zip=[IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        if (($zip.Entries.Name | Sort-Object) -join ',' -cne 'cover.png,easy.json,hard.json,insane.json,song.json,song.wav') {
            throw 'Unexpected files in the single-song package.'
        }
        foreach($entry in $zip.Entries){
            $stream=$entry.Open()
            try {$sha=(Get-FileHash -InputStream $stream).Hash} finally {$stream.Dispose()}
            if ($sha -cne (Get-FileHash -LiteralPath (Join-Path $Folder $entry.Name)).Hash) {
                throw "Build differs from ZIP for $($entry.Name)."
            }
        }
    } finally {$zip.Dispose()}
}
foreach ($bad in 'easy,Easy','easy,extra','hard,,insane') {
    Invoke-SongCommand @('new',$song,'--template','song','--charts',$bad) 'difficulty'
}
Invoke-SongCommand @('new',$song,'--template','song','--audio',"$out/missing.ogg") 'existing local'
Invoke-SongCommand @('new',$song,'--template','theme','--charts','easy') 'template song'
if (Test-Path $song) {throw 'Invalid creator options left a new song folder.'}
Invoke-SongCommand @('new',$song,'--template','song','--charts','easy,hard,insane')
$before=Get-SourceHashes $song
$plain=Invoke-SongCommand @('check',$song)
$charts=(Get-Content -LiteralPath "$song/song.json" -Raw | ConvertFrom-Json).charts
if ($charts.difficultyIndex -join ',' -cne '0,1,2' -or $charts.file -join ',' -cne 'easy.json,hard.json,insane.json' -or
    $plain.charts.id -join ',' -cne 'easy,hard,insane' -or $plain.audio.converted -or $plain.files -ne 6) {
    throw 'Expected three distinct difficulty entries and an unchanged PCM file.'
}
$preview=Invoke-SongCommand @('build',$song,'--output',"$out/preview")
if ($preview.action -ne 'folder' -or (Get-SourceHashes $preview.destination) -cne $before) {throw 'Preview changed the PCM project.'}
Invoke-SongCommand @('build',$song,'--output',"$out/preview") 'Already exists'
$packed=Invoke-SongCommand @('pack',$song,'--output',"$out/packs")
Test-SongArchive "$out/packs/my-song.zip" $preview.destination
if ($packed.action -ne 'archive' -or (Get-SourceHashes $song) -cne $before) {throw 'Packaging changed source files.'}
$subset="$out/hard-only"
Invoke-SongCommand @('new',$subset,'--template','song','--charts','hard')
if ((Get-Content "$subset/song.json" -Raw | ConvertFrom-Json).charts[0].difficultyIndex -ne 1 -or
    (Test-Path "$subset/easy.json") -or !(Test-Path "$subset/hard.json")) {throw 'A lone HARD chart must keep its native index.'}
$other="$out/other-song"
Invoke-SongCommand @('new',$other,'--template','song')
if (!(Test-Path "$other/chart.json")) {throw 'Default song lacks chart.json.'}
[IO.File]::WriteAllBytes("$other/music.ogg",[byte[]](1,2,3))
Invoke-SongCommand @('pack',$other,'--output',"$out/packs") 'Multiple audio files'
if (Test-Path "$out/packs/other-song.zip") {throw 'Ambiguous audio generated a package.'}
Write-Output 'PASS Creator multi-chart song, PCM fidelity, preview, ZIP, dual sources and invalid options'
if (!$WithFFmpeg) {return}
foreach ($pair in 'ogg,libvorbis','mp3,libmp3lame','flac,flac','wav,pcm_s16le') {
    $ext,$codec=$pair.Split(',')
    $project="$out/track-$ext"
    $inputFile="$out/示例 音乐.$ext"
    & ffmpeg -v error -nostdin -n -i "$song/song.wav" -threads 1 -ar 44100 -ac 2 -c:a $codec $inputFile
    if ($LASTEXITCODE) {throw "Test audio encoding failed for $ext"}
    $hash=(Get-FileHash -LiteralPath $inputFile).Hash
    Invoke-SongCommand @('new',$project,'--template','song','--charts','easy,hard,insane','--audio',$inputFile)
    if ((Test-Path "$project/song.wav") -or $hash -cne (Get-FileHash "$project/music.$ext").Hash) {
        throw 'Creator left a template recording or changed source bytes.'
    }
    $start=Get-SourceHashes $project
    $read=Invoke-SongCommand @('check',$project)
    $mono=Invoke-SongCommand @('check',$project,'--mono')
    $build=Invoke-SongCommand @('build',$project,'--output',"$out/preview")
    $zip=Invoke-SongCommand @('pack',$project,'--output',"$out/packs")
    if (!$read.audio.converted -or $read.audio.channels -ne 2 -or $read.audio.sampleRate -ne 44100 -or
        [Math]::Abs($read.audio.seconds - $plain.audio.seconds) -gt 0.1 -or $mono.audio.channels -ne 1 -or
        $start -cne (Get-SourceHashes $project) -or $hash -cne (Get-FileHash -LiteralPath $inputFile).Hash) {
        throw "Conversion or source preservation failed for $ext."
    }
    Test-SongArchive $zip.destination $build.destination
    $recheck=Invoke-SongCommand @('check',$build.destination)
    if ($recheck.audio.converted -or $recheck.charts.Count -ne 3) {throw 'Output was not a standalone PCM song.'}
    Write-Output "PASS $ext source, stereo, mono, PCM-only ZIP and preview"
}
$explicit=Invoke-SongCommand @('check',$other,'--audio',"$out/track-ogg/music.ogg")
if (!$explicit.audio.converted) {throw 'Explicit audio did not override the selection.'}
Invoke-SongCommand @('pack',$other,'--audio',"$other/music.ogg",'--output',"$out/packs") 'ffprobe'
if (Test-Path "$out/packs/other-song.zip") {throw 'Corrupted audio was published.'}
Write-Output 'PASS explicit audio selection and refusal of corrupted OGG'
