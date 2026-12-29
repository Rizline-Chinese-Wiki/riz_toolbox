#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory,
      [switch]$WithFFmpeg)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$tool=Join-Path $kit 'New-RizSong.ps1'
$sample=Join-Path $kit 'samples/LocalLibrary/Charts/tide-signal'
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Keep previous LOCAL author results. Select a new test directory.' }
$null=[IO.Directory]::CreateDirectory($out)
function Assert-SongRejection([scriptblock]$Call,[string]$Message) {
    try { $null=& $Call } catch {
        if ($_.Exception.Message -notmatch $Message) { throw }
        return
    }
    throw "A LOCAL operation should have been refused ($Message)."
}
function Get-SongHashes([string]$Directory) {
    @(Get-ChildItem -LiteralPath $Directory -File -Force | Sort-Object Name | ForEach-Object {
        $_.Name+' '+(Get-FileHash -LiteralPath $_.FullName).Hash
    })
}
$before=Get-SongHashes $sample
$checked=& $tool $sample -Json | ConvertFrom-Json
if ($checked.action -cne 'check' -or $null -ne $checked.destination -or $checked.files -ne 4 -or
    $checked.charts[0].notes -ne 1 -or $checked.audio.converted -or $checked.registeredItems -ne 3) {
    throw 'The untouched example did not pass the shared CPU readers.'
}
$source="$out/编辑 目录/custom-song"
$made=& $tool $sample -Folder $source
if ($made.action -cne 'folder' -or $made.id -cne 'custom-song' -or (Compare-Object $before (Get-SongHashes $source))) {
    throw 'Creating an editable folder changed the assets.'
}
Assert-SongRejection { & $tool $sample -Folder $source } 'Already exists'
$song=Get-Content -LiteralPath "$source/song.json" -Raw | ConvertFrom-Json
$song.title='双难度测试'
$song.artist='作者'
$other=$song.charts[0].PSObject.Copy()
$other.id='hard'
$other.difficultyIndex=1
$other.name='Hard'
$other.file='hard.json'
$song.charts+=@($other)
Copy-Item -LiteralPath "$source/chart.json" -Destination "$source/hard.json"
$song|ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$source/song.json" -Encoding utf8BOM
'not a song asset' | Set-Content -LiteralPath "$source/ignored.txt"
$valid=Get-SongHashes $source
$zipPath="$out/曲包 01.zip"
$folder='BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/custom-song'
$published=& $tool $source -ArchivePath $zipPath
if ($published.title -cne $song.title -or $published.charts.Count -ne 2 -or $published.registeredItems -ne 4 -or
    $published.files -ne 5 -or $published.retainedBytes -ne $checked.retainedBytes+8*(Get-Item "$source/hard.json").Length) {
    throw 'The author tool did not count the actual distinct difficulty registrations.'
}
$zipHash=(Get-FileHash -LiteralPath $zipPath).Hash
$zip=[IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $expected=@('song.json','song.wav','cover.png','chart.json','hard.json')|ForEach-Object {"$folder/$_"}
    if (Compare-Object $expected @($zip.Entries.FullName) -CaseSensitive) { throw 'Unexpected LOCAL archive payload.' }
    foreach($entry in $zip.Entries) {
        $inputFile=$entry.Open()
        try {
            if ((Get-FileHash -InputStream $inputFile).Hash -cne (Get-FileHash -LiteralPath "$source/$($entry.Name)").Hash) {
                throw 'Song archive payload changed.'
            }
        } finally { $inputFile.Dispose() }
    }
} finally { $zip.Dispose() }
Assert-SongRejection { & $tool $source -ArchivePath $zipPath } 'Already exists'
if ((Get-FileHash -LiteralPath $zipPath).Hash -cne $zipHash) { throw 'Existing ZIP was overwritten.' }
$game="$out/isolated target"
Assert-SongRejection { & $tool $source -GameDirectory $game } 'Install the framework'
function Initialize-SongTarget([string]$game) {
    foreach ($name in 'plugins/RizToolbox/RizToolbox.Loader.dll','RizToolbox/mods/sample.local-library/LocalLibrary.dll',
             'RizToolbox/mods/sample.local-library/plugin.json') {
        $file="$game/BepInEx/$name"
        $null=[IO.Directory]::CreateDirectory((Split-Path -Parent $file))
        [IO.File]::WriteAllText($file,'test marker')
    }
}
Initialize-SongTarget $game
$deployed=& $tool $source -GameDirectory $game
if ($deployed.action -cne 'deploy' -or $deployed.id -cne 'custom-song' -or
    (Compare-Object @($valid | Where-Object {$_ -notlike 'ignored.txt *'}) (Get-SongHashes "$game/$folder"))) {
    throw 'The installed song did not match the author files.'
}
Assert-SongRejection { & $tool $source -Id 'CUSTOM-SONG' -GameDirectory $game } 'already contains'
$broken=Join-Path (Split-Path -Parent "$game/$folder") 'broken'
$null=[IO.Directory]::CreateDirectory($broken)
[IO.File]::WriteAllText("$broken/song.json",'{')
$next=& $tool $sample -GameDirectory $game
if ($next.warnings.Count -ne 1 -or $next.warnings[0] -notlike '*broken*' -or
    (Compare-Object $before (Get-SongHashes $next.destination))) { throw 'A broken sibling affected an independent song.' }
# Reused JSON still costs one registration per declared difficulty.
$many="$out/many"
$null=& $tool $sample -Folder $many
$manifest=Get-Content -LiteralPath "$many/song.json" -Raw|ConvertFrom-Json
$manifest.charts=@(1..16|ForEach-Object { $copy=$manifest.charts[0].PSObject.Copy(); $copy.id="diff-$_"; $copy })
$manifest|ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$many/song.json" -Encoding utf8
$large=& $tool $many -GameDirectory $game
if ($large.registeredItems -ne 18 -or $large.files -ne 4) { throw 'Repeated files were not counted per registration.' }
Assert-SongRejection { & $tool $many -Id 'excess' -GameDirectory $game } 'library would need 43 assets'
if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent "$game/$folder") 'excess')) { throw 'Over-quota deployment left a song.' }
Assert-SongRejection { & $tool $source -Id '../escape' -ArchivePath "$out/no.zip" } 'Use -Id'
Assert-SongRejection { & $tool $source -Id 'con' } 'Use -Id'
if ((Compare-Object $valid (Get-SongHashes $source)) -or (Compare-Object $before (Get-SongHashes $sample))) {
    throw 'Source changed during checks or packaging.'
}
foreach ($bad in 'name','counter','duplicate','missing','notes','segment','cover','wav','quota','upload') {
    $dir="$out/invalid-$bad"
    $null=& $tool $sample -Folder $dir
    $manifest=Get-Content -LiteralPath "$dir/song.json" -Raw|ConvertFrom-Json
    $chart=Get-Content -LiteralPath "$dir/chart.json" -Raw|ConvertFrom-Json
    switch ($bad) {
        name { $manifest.charts[0].file='../other.json'; $reason='charts\[0\].file' }
        counter { $manifest.charts[0].maxHit=0; $reason='maxHit' }
        duplicate { $manifest.charts+=@($manifest.charts[0]); $reason='distinct' }
        missing { $manifest.charts[0].file='absent.json'; $reason='absent.json' }
        notes { $chart.lines[0].notes=@(); $reason='note' }
        segment { $chart.lines[0].linePoints=@($chart.lines[0].linePoints[0]); $reason='linePoints' }
        cover { [IO.File]::WriteAllBytes("$dir/cover.png",[byte[]](1,2)); $reason='cover.png' }
        wav { [IO.File]::WriteAllBytes("$dir/song.wav",[byte[]](1,2)); $reason='song.wav' }
        upload {
            # This valid PCM16 file fits the disk limit exactly. Its float
            # samples plus the selected cover cannot fit the Unity clip budget.
            $file=[IO.File]::OpenWrite("$dir/song.wav")
            try {
                $file.SetLength(32MB)
                $file.Position=4
                $file.Write([BitConverter]::GetBytes([int](32MB-8)))
                $file.Position=40
                $file.Write([BitConverter]::GetBytes([int](32MB-44)))
            } finally { $file.Dispose() }
            $reason='64 MiB upload limit'
        }
        quota {
            $file=[IO.File]::OpenWrite("$dir/song.wav")
            try { $file.SetLength(32MB+1) } finally { $file.Dispose() }
            $reason='Use -Audio'
        }
    }
    $chart|ConvertTo-Json -Depth 24 | Set-Content "$dir/chart.json" -Encoding utf8
    $manifest|ConvertTo-Json -Depth 8 | Set-Content "$dir/song.json" -Encoding utf8
    Assert-SongRejection { & $tool $dir -ArchivePath "$out/no.zip" } $reason
}
if (Test-Path -LiteralPath "$out/no.zip") { throw 'A rejected song left a partial archive.' }
Write-Output 'PASS LOCAL offline folder, metadata, chart, PNG/WAV, two difficulties, ZIP, deploy and collision handling'

# Re-open the exact output of the author tool, even if someone renamed the
# download. Validate before publishing and do not touch the old song.
$game="$out/archive target"
Initialize-SongTarget $game
$null=& $tool $source -GameDirectory $game
$imported=& $tool $zipPath -Json | ConvertFrom-Json
if ($imported.action -cne 'check' -or $imported.id -cne 'custom-song' -or
    $imported.title -cne $song.title -or $imported.charts.Count -ne 2 -or
    $imported.retainedBytes -ne $published.retainedBytes -or $imported.audio.converted) {
    throw 'The game-relative ZIP failed the same check as its source.'
}
$unpacked=& $tool $zipPath -Folder "$out/round-trip"
if ($unpacked.id -cne 'round-trip' -or (Compare-Object (Get-SongHashes "$game/$folder") (Get-SongHashes $unpacked.destination))) {
    throw 'A ZIP round trip changed the song.'
}
Assert-SongRejection { & $tool $zipPath -GameDirectory $game } 'already contains'
Assert-SongRejection { & $tool $zipPath -Audio "$sample/song.wav" } 'Use -Folder'
Assert-SongRejection { & $tool $zipPath -Id '../escape' -GameDirectory $game } 'Use -Id'
$originalFiles=Get-SongHashes "$game/$folder"
$both=& $tool $zipPath -GameDirectory $game -KeepBoth
if ($both.id -cne 'custom-song-2' -or $both.action -cne 'deploy' -or
    (Compare-Object $originalFiles (Get-SongHashes $both.destination)) -or
    (Compare-Object $originalFiles (Get-SongHashes "$game/$folder"))) {
    throw 'A second ZIP deployment must preserve both copies.'
}
$library=Split-Path -Parent "$game/$folder"
# This test deliberately creates a file in the way of a numbered directory.
[IO.File]::WriteAllText("$library/custom-song-3",'retained')
$other=& $tool $source -GameDirectory $game -Id 'CUSTOM-SONG' -KeepBoth
if ($other.id -cne 'CUSTOM-SONG-4' -or (Compare-Object $originalFiles (Get-SongHashes $other.destination)) -or
    [IO.File]::ReadAllText("$library/custom-song-3") -cne 'retained') { throw 'A file or case-only collision was overlooked.' }

# A browser copy number on a flat download is independent of installed song numbering.
$download="$out/custom-song (12).zip"
[IO.Compression.ZipFile]::CreateFromDirectory($unpacked.destination,$download)
$downloadHash=(Get-FileHash -LiteralPath $download).Hash
$installed=& $tool $download -GameDirectory $game -KeepBoth
if ($installed.id -cne 'custom-song-5' -or $installed.charts.Count -ne 2 -or
    [IO.Path]::GetFileName($installed.destination) -cne $installed.id -or
    [IO.File]::ReadAllText("$library/custom-song-3") -cne 'retained' -or
    (Get-FileHash -LiteralPath $download).Hash -cne $downloadHash) { throw 'Incorrect flat ZIP copy or changed download.' }
foreach ($path in "$game/$folder",$both.destination,$other.destination,"$library/custom-song-5") {
    if (Compare-Object $originalFiles (Get-SongHashes $path)) { throw "Changed song files in $path." }
}
$unknown="$out/custom-song (copy).zip"
Copy-Item -LiteralPath $download -Destination $unknown
$named=& $tool $unknown -Id 'manual-song'
if ($named.id -cne 'manual-song') { throw 'An explicit song ID must override the download name.' }
& {
    $PSNativeCommandUseErrorActionPreference=$false
    $cli="$kit/tools/creator/riz.dll"
    $preview=& dotnet $cli doctor --package $download --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $preview.kind -cne 'song' -or $preview.id -cne 'custom-song' -or
        $preview.archiveSha256 -ine $downloadHash) { throw 'Player preflight chose the wrong flat song.' }
    $refused=& dotnet $cli doctor --package $unknown --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 1 -or $refused.status -cne 'rejected' -or !$refused.error.Contains('my-song.zip')) {
        throw 'Player preflight must explain how to rename an invalid flat ZIP.'
    }
}
Write-Output 'PASS LOCAL flat download numbering, preflight, explicit ID and unchanged difficulty files'

$longId='z'*64
$null=& $tool $sample -GameDirectory $game -Id $longId
$truncated=& $tool $sample -GameDirectory $game -Id $longId -KeepBoth
if ($truncated.id -cne (('z'*62)+'-2') -or (Compare-Object $before (Get-SongHashes $truncated.destination))) {
    throw 'Numbered song IDs must stay within 64 characters.'
}
if ((Get-FileHash -LiteralPath $zipPath).Hash -cne $zipHash) { throw 'The source ZIP was changed.' }
Write-Output 'PASS LOCAL ZIP check, folder, import, two difficulties, preserved bytes and numbered ID collisions'

function New-TestSongArchive([string]$Kind) {
    $file="$out/$Kind.zip"
    $zip=[IO.Compression.ZipFile]::Open($file,[IO.Compression.ZipArchiveMode]::Create)
    try {
        $prefix=switch ($Kind) {
            'flat' { '' }
            'deep' { 'one/two/' }
            'parent' { '../' }
            'reserved' { 'nul/' }
            'slash' { 'song\' }
            default { 'one/' }
        }
        if ($Kind -eq 'single') { $null=$zip.CreateEntry('one/') }
        foreach ($name in 'song.json','chart.json','cover.png','song.wav') {
            if ($Kind -eq 'missing' -and $name -eq 'song.wav') { continue }
            $storedName=if ($Kind -eq 'case' -and $name -eq 'chart.json') { 'Chart.json' } else { $name }
            $item=$zip.CreateEntry($prefix+$storedName,[IO.Compression.CompressionLevel]::NoCompression)
            if ($Kind -eq 'link' -and $name -eq 'song.wav') { $item.ExternalAttributes=0xa1ff0000 }
            $writer=$item.Open()
            try {
                if ($Kind -eq 'huge' -and $name -eq 'song.json') {
                    $writer.Write([byte[]]::new(65537))
                } else {
                    $writer.Write([IO.File]::ReadAllBytes("$sample/$name"))
                }
            } finally { $writer.Dispose() }
        }
        switch ($Kind) {
            'duplicate' { $null=$zip.CreateEntry('one/SONG.JSON') }
            'many' { foreach ($i in 1..32) { $null=$zip.CreateEntry("one/chart$i.json") } }
            'two' { $null=$zip.CreateEntry('two/song.json') }
            'escape' { $null=$zip.CreateEntry('one/../escape.json') }
            'extra' { $null=$zip.CreateEntry('one/extra.json') }
            'dll' { $null=$zip.CreateEntry('one/payload.dll') }
            'otherdir' { $null=$zip.CreateEntry('two/') }
        }
    } finally { $zip.Dispose() }
    if ($Kind -eq 'damage') {
        # Change a sample in a stored WAV. Its layout is valid but the ZIP CRC is stale.
        $bytes=[IO.File]::ReadAllBytes($file)
        $i=[Text.Encoding]::ASCII.GetString($bytes).LastIndexOf('RIFF',[StringComparison]::Ordinal)
        if ($i -lt 0) { throw 'Expected a stored WAV in the ZIP.' }
        $bytes[$i+100]=$bytes[$i+100] -bxor 1
        [IO.File]::WriteAllBytes($file,$bytes)
    }
    return $file
}
foreach ($shape in 'flat','single') {
    $inputArchive=New-TestSongArchive $shape
    $data=& $tool $inputArchive
    $expectedId=if ($shape -eq 'flat') { 'flat' } else { 'one' }
    if ($data.id -cne $expectedId -or $data.files -ne 4) { throw 'Single-folder or flat ZIP not recognized.' }
}
$reject=@{
    'duplicate'='Duplicate name'; 'two'='one song'; 'deep'='plain song folder'; 'parent'='plain song folder'
    'slash'='relative files'; 'reserved'='plain song folder'; 'escape'='one song'; 'link'='relative files'
    'missing'='Missing song ZIP'; 'extra'='not referenced'; 'dll'='one song'; 'otherdir'='same ZIP folder'
    'huge'='song.json must be'; 'damage'='checksum|CRC|corrupt'
    'case'='Missing song ZIP file: chart.json'; 'many'='Too many entries'
}
$oldChildren=@(Get-ChildItem -LiteralPath $library -Force -Name)
foreach ($item in $reject.GetEnumerator()) {
    $inputArchive=New-TestSongArchive $item.Key
    Assert-SongRejection { & $tool $inputArchive -GameDirectory $game -Id 'refused' -KeepBoth } $item.Value
}
if ((Compare-Object $oldChildren @(Get-ChildItem -LiteralPath $library -Force -Name)) -or
    (Compare-Object $originalFiles (Get-SongHashes "$game/$folder"))) {
    throw 'An invalid ZIP changed an installed song or left a partial directory.'
}
Write-Output "PASS LOCAL flat and single-folder ZIPs, $($reject.Count) malformed archive refusals without a deployment"

if ($WithFFmpeg) {
    $audio="$out/stereo 120s.wav"
    & ffmpeg -nostdin -v error -n -stream_loop -1 -i "$sample/song.wav" -t 120 -ac 2 -ar 44100 -c:a pcm_s16le -bitexact "$audio"
    if ($LASTEXITCODE -ne 0 -or (Get-Item -LiteralPath $audio).Length -le 16MB) { throw 'Missing long stereo fixture.' }
    $original=(Get-FileHash -LiteralPath $audio).Hash
    $fit=& $tool $sample -Audio $audio -Folder "$out/stereo"
    $repeat=& $tool "$out/stereo"
    if (!$fit.audio.converted -or $fit.audio.channels -ne 2 -or $fit.audio.sampleRate -ne 44100 -or
        $fit.audio.bytes -ne 21168044 -or $fit.audio.seconds -ne 120 -or $repeat.audio.seconds -ne 120 -or
        $original -cne (Get-FileHash -LiteralPath $audio).Hash) { throw 'The 120 second stereo conversion did not round-trip.' }
    $null=& $tool $sample -Folder "$out/raw"
    Copy-Item -LiteralPath $audio -Destination "$out/raw/song.wav" -Force
    $raw=& $tool "$out/raw" -Folder "$out/copy"
    if ($raw.audio.converted -or $raw.retainedBytes -ne $checked.retainedBytes -or $raw.uploadBytes -le 32MB -or
        $raw.uploadBytes -gt 64MB -or (Get-FileHash -LiteralPath "$out/copy/song.wav").Hash -cne $original) {
        throw 'The unconverted long WAV or its indexed memory estimate changed.'
    }
    $shared=& $tool "$out/raw" -ArchivePath "$out/shared stereo.zip"
    $installed=& $tool $shared.destination -GameDirectory $game
    if ($installed.id -cne 'raw' -or $installed.audio.converted -or $installed.audio.seconds -ne 120 -or
        $installed.uploadBytes -ne $raw.uploadBytes -or $installed.retainedBytes -ne $raw.retainedBytes -or
        (Compare-Object (Get-SongHashes "$out/raw") (Get-SongHashes $installed.destination)) -or
        (Get-FileHash -LiteralPath "$($installed.destination)/song.wav").Hash -cne $original) {
        throw 'A ZIP round trip changed the long stereo track or its budgets.'
    }
    Write-Output 'PASS unchanged 120s stereo ZIP import and deployment, including SHA-256 of every file'
    $long="$out/210s.wav"
    & ffmpeg -nostdin -v error -n -stream_loop -1 -i "$sample/song.wav" -t 210 -ac 2 -ar 44100 -c:a pcm_s16le -bitexact $long
    if ($LASTEXITCODE -ne 0 -or (Get-Item -LiteralPath $long).Length -le 32MB) { throw 'Missing over-budget fixture.' }
    $small=& $tool $sample -Audio $long
    if ($small.audio.sampleRate -ne 32000 -or $small.audio.channels -ne 2 -or $small.audio.seconds -ne 210 -or
        $small.audio.bytes -gt 32MB) { throw 'Expected a complete lower-rate track.' }
    $one=& $tool $sample -Audio $audio -Mono
    if ($one.audio.channels -ne 1 -or $one.audio.sampleRate -ne 44100 -or $one.audio.seconds -ne 120) { throw 'Mono opt-in failed.' }
    foreach($format in 'flac','mp3','ogg') {
        $targetFile="$out/短音频.$format"
        $encoder=if ($format -eq 'ogg') { 'libvorbis' } elseif ($format -eq 'mp3') { 'libmp3lame' } else { 'flac' }
        & ffmpeg -nostdin -v error -n -i "$sample/song.wav" -c:a $encoder "$targetFile"
        if ($LASTEXITCODE -ne 0) { throw "Cannot generate $format test input." }
        $decoded=& $tool $sample -Audio "$targetFile"
        if (!$decoded.audio.converted -or [math]::Abs($decoded.audio.seconds-6.25) -gt 0.15) { throw "Unexpected $format duration." }
    }
    Write-Output 'PASS WAV, MP3, OGG and FLAC conversion with Unicode filenames'
    Write-Output "PASS 120s 44100 Hz stereo PCM16 unchanged ($($fit.audio.bytes) bytes), mono opt-in, 210s at 32000 Hz"
}
