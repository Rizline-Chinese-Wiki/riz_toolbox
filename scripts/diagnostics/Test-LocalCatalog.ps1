#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory, [Parameter(Mandatory)][string]$Out,
      [Parameter(Mandatory)][string]$KitDirectory, [switch]$ProbeProtection, [switch]$RunSong,
      [switch]$IsolatedDesktop, [switch]$UseInstalledFolderDemo, [switch]$TestFolderActivation,
      [switch]$UsePlayerLocalOptIn, [string]$StandardPlayerZip, [switch]$TestPracticePause, [string]$RestoreDirectory,
      [switch]$LongChart, [switch]$DenseTail, [switch]$TestLatePlayback, [switch]$TestPauseRetry, [switch]$TestQueuedRetry,
      [switch]$TestResultPage, [switch]$TestResultMusic, [switch]$TestResultExit, [switch]$TestScoreCard,
      [switch]$TestDeferredResultMusic, [ValidateRange(1,40)][int]$SongCycles=1, [switch]$CycleDifficulties,
      [ValidateRange(30,600)][int]$StartupTimeoutSeconds=120,
      [ValidateSet('Hidden','Shown')][string]$ObserverScore,
      [ValidateSet('Observe','Return','RetryAndReturn','PauseBack', IgnoreCase=$false)][string]$ResultAction='Observe')
if ($ObserverScore -and (!$IsolatedDesktop -or $ResultAction -cnotin 'Return','RetryAndReturn')) {
    throw 'Check be.789 observers on an isolated desktop with Return or RetryAndReturn.'
}
if ($ResultAction -cne 'Observe' -and !$RunSong) { throw 'Result actions require -RunSong.' }
if ($UseInstalledFolderDemo -and !$RunSong) { throw 'The folder consumer requires -RunSong.' }
if ($IsolatedDesktop -and (!$RunSong -or !$IsWindows)) { throw 'An isolated desktop requires Windows and -RunSong.' }
if ($DenseTail -and !$LongChart) { throw '-DenseTail requires -LongChart.' }
if ($LongChart -and (!$RunSong -or $ResultAction -cne 'Return')) {
    throw 'The long-chart performance probe needs -RunSong -ResultAction Return.'
}
if ($TestFolderActivation -and (!$UseInstalledFolderDemo -or $LongChart -or $ResultAction -ceq 'Observe')) {
    throw 'Use -TestFolderActivation with the installed short folder demo and a return to the song list.'
}
if ($TestLatePlayback -and (!$IsolatedDesktop -or !$UseInstalledFolderDemo -or $TestFolderActivation -or
    !$RunSong -or $LongChart -or $ResultAction -cne 'Return')) {
    throw 'Late playback needs a single short folder run on the isolated desktop with -ResultAction Return.'
}
if ($ResultAction -ceq 'PauseBack' -and !$IsolatedDesktop) {
    throw 'PauseBack requires an isolated desktop.'
}
if ($TestScoreCard -and (!$IsolatedDesktop -or !$RunSong -or $ResultAction -ceq 'Observe')) {
    throw 'Check both stock score cards on an isolated LOCAL run with a return to LevelList.'
}
if (($TestResultPage -or $TestResultMusic -or $TestResultExit) -and (!$RunSong -or !$IsolatedDesktop -or $ResultAction -cnotin 'Return','RetryAndReturn')) {
    throw 'Verify the original results on an isolated desktop with Return or RetryAndReturn.'
}
if ($TestDeferredResultMusic -and (!$IsolatedDesktop -or !$RunSong -or !$LongChart -or !$DenseTail -or
    $ResultAction -cne 'Return' -or !$TestResultPage -or !$TestResultMusic -or !$TestResultExit -or
    $UseInstalledFolderDemo -or $StandardPlayerZip)) {
    throw 'Use -TestDeferredResultMusic only with the generated fixture and -IsolatedDesktop -RunSong -LongChart -DenseTail -ResultAction Return -TestResultPage -TestResultMusic -TestResultExit.'
}
if ($TestQueuedRetry -and (!$TestPauseRetry -or !$StandardPlayerZip)) {
    throw 'Use -TestQueuedRetry with -TestPauseRetry and -StandardPlayerZip. Tests SDK requests only, not physical keys.'
}
if ($TestPauseRetry -and (!$IsolatedDesktop -or !$RunSong -or $LongChart -or $TestLatePlayback -or
    $ResultAction -cne 'RetryAndReturn')) {
    throw 'Use -TestPauseRetry on an isolated desktop with a short -RunSong -ResultAction RetryAndReturn.'
}
if ($TestPracticePause -and !$StandardPlayerZip) { throw 'Practice pause verification requires the installed Standard LOCAL Player ZIP.' }
$cycling=$SongCycles -gt 1
if ($CycleDifficulties -and $SongCycles -lt 3) { throw '-CycleDifficulties needs at least three visits. Use -SongCycles 3 or more.' }
if ($cycling -and (!$StandardPlayerZip -or $ResultAction -cne 'Return' -or $TestPracticePause -or
    !$TestResultPage -or !$TestResultExit -or !$TestResultMusic -or !$TestScoreCard)) {
    throw 'Song cycles require the Standard LOCAL Player, Return, score card and stock result page, music and exit checks.'
}
if ($StandardPlayerZip) {
    if (!$IsolatedDesktop -or !$RunSong -or (!$cycling -and $ResultAction -cne 'RetryAndReturn') -or $LongChart -or
        $TestFolderActivation -or ($TestPauseRetry -and $TestPracticePause) -or $TestLatePlayback -or $ObserverScore) {
        throw 'Use an isolated Standard Player with a short retry test or a separate alternating Return test.'
    }
    $UsePlayerLocalOptIn=$UseInstalledFolderDemo=$true
}
if ($RunSong) { $ProbeProtection=$true }

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')
. (Join-Path $PSScriptRoot 'LocalCatalogEvents.ps1')
$game=(Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
    throw 'Use an idle, isolated test copy outside Steam.'
}
$data=Join-Path $game 'BepInEx/RizToolbox'
$activation=Join-Path $data 'activation.json'
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$make=Join-Path $kit 'New-RizMod.ps1'
$sender=Join-Path $kit 'Send-HostCommand.ps1'
$id='fixture.local-catalog'
$target=Join-Path $data "mods/$id"
if ($UsePlayerLocalOptIn) {
    if (!$IsolatedDesktop -or !$RunSong) { throw 'Use a packaged LOCAL Player on an isolated desktop with -RunSong.' }
    $owner=Read-Status "$data/installation.json"
    $request=@($owner.files | Where-Object path -CEQ 'BepInEx/RizToolbox/local-play.json')
    if ($owner.variant -cne 'LOCAL' -or $request.Count -ne 1 -or
        (Get-FileHash -LiteralPath "$data/local-play.json").Hash -ine $request[0].sha256) {
        throw 'The installed LOCAL Player must own the unchanged LOCAL opt-in.'
    }
}
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $Out)) { throw 'Use a fresh output and an unoccupied test ID.' }
$config=Get-Content -LiteralPath "$data/runtime.json" -Raw | ConvertFrom-Json
if ($StandardPlayerZip) {
    . "$PSScriptRoot/StandardPlayerMods.ps1"
    $player=Get-VerifiedLocalPlayer $game $kit $StandardPlayerZip
} elseif ($config.mode -ine 'Developer' -or $config.enableProofPlugins) {throw 'Use Developer mode without proof plugins.'}
if ($ObserverScore -and !(Test-Path -LiteralPath "$game/.riz-toolbox/observers-be789.json" -PathType Leaf)) {
    throw 'Enable the bundled be.789 observers with Creator before checking their callbacks.'
}
if ($IsolatedDesktop) { Assert-IsolatedSteamClient }
foreach ($p in @("$game/Rizline.exe",$activation,"$data/mods")) {
    while ($p) {
        if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path refused: $p" }
        $p=Split-Path -Parent $p
    }
}
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if ([IO.Path]::GetPathRoot($Out) -ine [IO.Path]::GetPathRoot($game)) {throw 'Keep results on the same drive as the isolated game.'}
$null=New-Item -ItemType Directory -Path $Out
$project=Join-Path $Out 'CatalogCheck'
$restoreArgs=@{}
if ($RestoreDirectory) { $restoreArgs.RestoreDirectory=$RestoreDirectory }
$original=[IO.File]::ReadAllBytes($activation)
[IO.File]::WriteAllBytes("$Out/activation.before.json",$original)
$settings=Get-Content -LiteralPath $activation -Raw | ConvertFrom-Json
if ($settings.schemaVersion -ne 1 -or $settings.data.id -contains $id) {throw 'Unexpected activation history for this test ID.'}
if ($StandardPlayerZip -and (Compare-Object $player.mods $settings.data.id -CaseSensitive)) {
    throw 'Expected exactly the bundled mods in the isolated activation file.'
}
foreach ($row in $settings.data) {
    $row.desiredEnabled=[bool]$StandardPlayerZip
    $row.explicitlyDisabled=!$StandardPlayerZip
}
$settings.data=@($settings.data)+@([ordered]@{id=$id;desiredEnabled=$true;explicitlyDisabled=$false})
if ($UseInstalledFolderDemo) {
    $provider='sample.local-library'
    $folder="$data/plugin-storage/storage/plugin-$provider/data/Charts/tide-signal"
    if ((Read-Status "$data/mods/$provider/plugin.json").id -cne $provider -or
        !(Test-Path -LiteralPath "$data/mods/$provider/LocalLibrary.dll" -PathType Leaf)) {
        throw 'Install the LOCAL folders demo ZIP into this isolated copy first.'
    }
    foreach ($name in 'song.json','cover.png','song.wav','chart.json') {
        if ((Get-FileHash -LiteralPath "$folder/$name").Hash -cne
            (Get-FileHash -LiteralPath "$kit/samples/LocalLibrary/Charts/tide-signal/$name").Hash) {
            throw "Folder song differs from the author kit: $name."
        }
    }
    if ($TestFolderActivation) {
        $browser='tools.local-catalog'
        if ((Read-Status "$data/mods/$browser/plugin.json").id -cne $browser -or
            !(Test-Path -LiteralPath "$data/mods/$browser/RizToolbox.Examples.dll" -PathType Leaf)) {
            throw 'Install the LOCAL catalog browser from the same folder demo ZIP.'
        }
        # The probe handles navigation. Only the public command sender may
        # enable the two player plugins, after the song list has opened.
        $settings.data=@($settings.data | Where-Object { $_.id -cnotin @($provider,$browser) }) + @(
            [ordered]@{id=$provider;desiredEnabled=$false;explicitlyDisabled=$true}
            [ordered]@{id=$browser;desiredEnabled=$false;explicitlyDisabled=$true})
    } else {
        $settings.data=@($settings.data | Where-Object id -cne $provider)+@(
            [ordered]@{id=$provider;desiredEnabled=$true;explicitlyDisabled=$false})
    }
}
$lateId='fixture.late-playback'
$lateTarget=Join-Path $data "mods/$lateId"
$lateInstalled=$false
if ($TestLatePlayback) {
    if ($settings.data.id -contains $lateId -or (Test-Path -LiteralPath $lateTarget)) { throw 'Late playback test ID occupied.' }
    $settings.data=@($settings.data)+@([ordered]@{id=$lateId;desiredEnabled=$false;explicitlyDisabled=$true})
}
$child=$null
$deployed=$false
$packed=$null
$packedHashes=@{}
$probeOptions=if ($TestLatePlayback) { ', allowResume: false' } else { '' }
function Confirm-PackedFixture {
    $items=@(Get-ChildItem -LiteralPath $packed -Force)
    if ($items.Count -ne 5 -or $packedHashes.Count -ne 5 -or
        ((Get-Item -LiteralPath $packed -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected LOCAL folder fixture.'
    }
    foreach ($entry in $items) {
        if ($entry.PSIsContainer -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $packedHashes[$entry.Name] -cne (Get-FileHash -LiteralPath $entry.FullName).Hash) {
            throw "Packed fixture changed: $($entry.Name)"
        }
    }
}
$testDesktop=$null
$verifyResult=$false
$session=$null
$tag=[guid]::NewGuid().ToString('N')
function Send-Checked([string]$Action,[string]$Outcome='succeeded',[string]$PluginId=$id) {
    $snapshot=Read-Status "$data/status.json" -Wait
    if (!$snapshot) { throw "Status unavailable before $Action." }
    if ($child.HasExited -or $snapshot.stopped -or $snapshot.processResources.processId -ne $child.Id -or
        $snapshot.diagnostics.SessionId -cne $session) {
        throw "Session changed before $Action. Expected $($child.Id) / $session, observed $($snapshot.processResources.processId) / $($snapshot.diagnostics.SessionId). Exited $($child.HasExited)."
    }
    $r=& $sender -GameDirectory $game -Action $Action -PluginId $PluginId -WaitSeconds 20 -AwaitActivation:($Action -eq 'enable')
    $r.Receipt | ConvertTo-Json -Compress | Add-Content -LiteralPath "$Out/commands.ndjson"
    if ($r.Outcome -cne $Outcome -or $r.Receipt.sessionId -cne $session) { throw "Unexpected $Action outcome $($r.Outcome) $($r.Receipt.errorMessage)" }
}
try {
    # Use the published SDK and author template. Add a consumer to the generated
    # project only. The normal provider needs neither selection nor replacement.
    $null=& $make -Project $project -Id $id -Template riz-song @restoreArgs
    if ($LongChart -or $cycling) {
        $variant=@()
        if ($UseInstalledFolderDemo) { $variant+='--both' }
        elseif ($DenseTail) { $variant+='--dense-tail' }
        & python -B "$PSScriptRoot/local_soak.py" $project @variant
        if ($LASTEXITCODE) { throw 'Could not extend the isolated LOCAL template.' }
        if ($UseInstalledFolderDemo) {
            # Generate only from the checked author example. The packer must
            # copy the 120.25-second stereo track without a second conversion.
            $demo="$Out/tide-signal-long"
            $null=New-Item -ItemType Directory -Path $demo
            foreach ($name in 'cover.png','chart.json','hard.json') {
                Copy-Item -LiteralPath "$project/assets/$name" -Destination $demo
            }
            $song=Get-Content -LiteralPath "$folder/song.json" -Raw | ConvertFrom-Json
            $easy=$song.charts[0]
            $easy.maxHit=14
            $hard=$easy.PSObject.Copy()
            $hard.id='hard'; $hard.name='Hard'; $hard.file='hard.json'; $hard.difficultyIndex=1; $hard.maxHit=112
            $song.charts=@($easy,$hard)
            $song | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$demo/song.json" -Encoding utf8
            & ffmpeg -nostdin -v error -n -i "$project/assets/song.wav" -ac 2 -ar 44100 -c:a pcm_s16le -bitexact "$demo/song.wav"
            if ($LASTEXITCODE) { throw 'Cannot prepare the stereo source for the folder test.' }
            foreach ($name in 'song.json','cover.png','song.wav','chart.json','hard.json') {
                $packedHashes[$name]=(Get-FileHash -LiteralPath "$demo/$name").Hash
            }
            # Cross the same ZIP boundary as a song shared with another player.
            # Rename the file to prove the internal ID, not the download name, wins.
            $archive="$Out/shared song.zip"
            $created=& "$kit/New-RizSong.ps1" $demo -ArchivePath $archive
            if ($created.action -cne 'archive' -or $created.id -cne 'tide-signal-long' -or
                $created.destination -ine [IO.Path]::GetFullPath($archive) -or $created.files -ne 5) {
                throw 'Unexpected archive output.'
            }
            $created | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$Out/archive.json" -Encoding utf8
            $archiveDigest=(Get-FileHash -LiteralPath $archive).Hash
            $summary=& "$kit/New-RizSong.ps1" $archive -GameDirectory $game
            $expected=[IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $folder) 'tide-signal-long'))
            if ($summary.action -cne 'deploy' -or $summary.destination -ine $expected) { throw 'Unexpected output folder.' }
            $packed=$expected
            Confirm-PackedFixture
            if ($summary.id -cne $created.id -or $summary.files -ne $created.files -or
                $summary.retainedBytes -ne $created.retainedBytes -or $summary.uploadBytes -ne $created.uploadBytes -or
                (Get-FileHash -LiteralPath $archive).Hash -cne $archiveDigest) {
                throw 'The song or registration budget changed while importing the ZIP.'
            }
            $summary | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$Out/pack.json" -Encoding utf8
            if ($summary.audio.converted -or $summary.audio.channels -ne 2 -or $summary.audio.sampleRate -ne 44100 -or
                $summary.audio.seconds -ne 120.25 -or $summary.audio.bytes -le 16MB -or $summary.registeredItems -ne 4 -or
                $summary.charts.Count -ne 2 -or $summary.charts[0].notes -ne 14 -or $summary.charts[1].notes -ne 112) {
                throw 'Unexpected packed audio or difficulty data.'
            }
            $probeOptions=if ($DenseTail) { ', true, true' } else { ', true, false' }
        }
    }
    $manifest=Read-Status "$project/plugin.json"
    if (($manifest.requiredCapabilities -join ',') -cne 'riz.content.local.batch,riz.content.local.catalog') {
        throw 'Unexpected template requirements.'
    }
    $manifest.requiredCapabilities += 'riz.content.local.selection'
    $extra='AudioContentCapabilityIds.LocalCatalogSelection'
    if ($RunSong) {
        $manifest.requiredCapabilities += @('riz.lifecycle.observe','riz.navigation.menu','riz.data.read','riz.window.background-play')
        $extra+=', GameLifecycleCapabilityIds.Lifecycle, UiInputCapabilityIds.Navigation, DataCapabilityIds.Read, BackgroundPlayCapability.Id'
        if ($TestScoreCard) {
            $manifest.requiredCapabilities += 'riz.navigation.official-chart-selection'
            $extra += ', UiInputCapabilityIds.OfficialChartSelection'
        }
        if ($TestPracticePause) {
            $manifest.requiredCapabilities+=@('riz.runs.read','riz.ui.windows')
            $extra+=', AdapterOperationCapabilityIds.RunRead, UiInputCapabilityIds.Windows'
        }
        if (!$TestLatePlayback) {
            $manifest.requiredCapabilities += 'riz.gameplay.controls'
            $extra+=', GameplayCapabilityIds.Controls'
        }
        Copy-Item -LiteralPath "$PSScriptRoot/local-song-probe/LocalSongProbe.cs" -Destination $project
    }
    $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$project/plugin.json"
    $source=Get-Content -LiteralPath "$project/Plugin.cs" -Raw
    $check=@'
        var service = context.GetService<ILocalCatalogSelectionService>(AudioContentCapabilityIds.LocalCatalogSelection).Service
            ?? throw new InvalidOperationException("No selection service");
        var snapshot = catalog.Service.Read().Value!.Songs.Single(x => x.Song == song.Value.Snapshot.Song);
        using var selection = service.SelectRevision(snapshot, ChartId).Value!;
        if (!selection.IsCurrent || service.ReadCurrent().Value?.Song.Revision != snapshot.Revision)
            throw new InvalidOperationException("Wrong LOCAL selection revision");
        // DENIAL
        context.Log.Log(LogLevel.Info, "TAG selected");
'@
    if ($RunSong) {
        $check=$check.Replace('using var selection = service.SelectRevision(snapshot, ChartId).Value!;', 'var selection = context.Own(service.SelectRevision(snapshot, ChartId).Value!);')
        $check=$check.Replace('// DENIAL', 'new RizToolbox.Diagnostics.LocalSongProbe(context, selection, "TAG");')
    } else {
        $check=$check.Replace('// DENIAL', 'if (service.CheckPlaySupport().Error?.Code != ErrorCode.OperationUnsupported || selection.RequestPlay().Error?.Code != ErrorCode.OperationUnsupported) throw new InvalidOperationException("Expected no native play backend");')
    }
    $source=$source.Replace("`r`n","`n")
    $source=$source.Replace('AudioContentCapabilityIds.LocalCatalog' + [char]10, 'AudioContentCapabilityIds.LocalCatalog, ' + $extra + [char]10)
    $source=$source.Replace('        context.Log.Log(', $check.Replace('TAG',$tag) + [char]10 + '        context.Log.Log(')
    if ($UseInstalledFolderDemo) {
        # The observer does not register a song or resources of its own.
        $consumer=if ($cycling) {
            $rotateHard=$CycleDifficulties.IsPresent.ToString().ToLowerInvariant()
            "RizToolbox.Diagnostics.LocalSongProbe.Rotate(context, `"$tag`", $SongCycles, cycleDifficulties: $rotateHard)"
        } else {
            "_ = new RizToolbox.Diagnostics.LocalSongProbe(context, null, `"$tag`"$probeOptions)"
        }
        $source=$source.Substring(0,$source.IndexOf('    public void Enable(')) + @"
    public void Enable(IPluginContext context)
        => $consumer;
    public void Disable() { }
}
"@
        $source=$source.Replace('            AudioContentCapabilityIds.LocalContentBatch,' + [char]10, '')
        $manifest.requiredCapabilities=@($manifest.requiredCapabilities | Where-Object { $_ -cne 'riz.content.local.batch' })
        $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$project/plugin.json"
    }
    $source | Set-Content -LiteralPath "$project/Plugin.cs"
    if ($TestLatePlayback) {
        # No plugin declares controls before LOCAL has released the song.
        $lateProject=Join-Path $Out 'LatePlayback'
        $null=& $make -Project $lateProject -Id $lateId -Template riz-plugin
        $lateManifest=Read-Status "$lateProject/plugin.json"
        $lateManifest.requiredCapabilities=@('riz.gameplay.controls')
        $lateManifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$lateProject/plugin.json" -Encoding utf8
        # The template command also builds. Copy-Item would preserve a source
        # timestamp older than that DLL and let MSBuild reuse the template.
        [IO.File]::WriteAllBytes("$lateProject/Plugin.cs",
            [IO.File]::ReadAllBytes("$PSScriptRoot/late-playback-probe/Plugin.cs"))
        $late=& $make -Project $lateProject -GameDirectory $game
        $lateInstalled=$true
        if ($late.PluginId -cne $lateId) { throw 'Unexpected playback probe deployment.' }
    }
    $installed=& $make -Project $project -GameDirectory $game @restoreArgs
    $deployed=$true
    if ($installed.PluginId -cne $id) {throw 'Unexpected deployment path.'}
    if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) {throw 'Another session started.'}
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $activation -Encoding utf8
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $launch = @('-logFile',('"' + "$Out/player.log" + '"'))
    if ($ProbeProtection -and !$UsePlayerLocalOptIn) { $launch += '--riztoolbox-local-play' }
    if ($RunSong) { $launch += "--riztoolbox-local-fixture=$tag","--riztoolbox-local-result=$ResultAction" }
    if ($LongChart -or $cycling -or $TestLatePlayback -or $ResultAction -cin 'RetryAndReturn','PauseBack') { $launch += '--riztoolbox-local-timings' }
    if ($TestLatePlayback) { $launch += '--riztoolbox-playback-rate' }
    if ($TestPauseRetry) { $launch += '--riztoolbox-local-pause-retry' }
    if ($TestQueuedRetry) { $launch += '--riztoolbox-local-queued-retry' }
    if ($TestResultExit) { $launch += '--riztoolbox-local-result-loop' }
    if ($TestDeferredResultMusic) { $launch += '--riztoolbox-local-result-deferred' }
    if ($TestScoreCard) { $launch += '--riztoolbox-test-score-card' }
    if ($TestPracticePause) { $launch += '--riztoolbox-practice-pause' }
    # Cold Steam/Unity startup is separate from the in-song timing budget.
    $startupWatch=[Diagnostics.Stopwatch]::StartNew()
    if ($IsolatedDesktop) {
        Assert-IsolatedSteamClient
        $testDesktop=[RizControlProbeWindow]::new()
        $child=$testDesktop.StartLocalTest($game,[string[]]$launch)
    } else {
        $child=Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru -ArgumentList $launch
    }
    $child.Id | Set-Content -LiteralPath "$Out/pid.txt"
    if ($UsePlayerLocalOptIn) {
        [ordered]@{ pid=$child.Id; fingerprint=$owner.fingerprint; localPlaySha256=$request[0].sha256
            playArgument=('--riztoolbox-local-play' -cin $launch) } |
            ConvertTo-Json | Set-Content -LiteralPath "$Out/player-opt-in.json" -Encoding utf8
    }
    # Keep the snapshot that passed each wait. A second open can observe a
    # transient sharing violation while the host replaces status.json.
    $observed=@{}
    if ($TestFolderActivation) {
        Wait-Observation $StartupTimeoutSeconds {
            $observed.before=$current=Read-Status "$data/status.json"
            $current -and !$current.stopped -and $current.processResources.processId -eq $child.Id -and
                $current.diagnostics.SessionId -and $current.scene -ceq 'LevelList' -and
                (Test-LocalFixtureProgress @(Read-LocalFixtureEvents $data $current.diagnostics.SessionId $tag) waiting)
        } 'the empty folder catalog on the original song list'
        $before=$observed.before
        $batchSession=$before.diagnostics.SessionId
        if (!$batchSession -or $child.HasExited -or $before.stopped -or $before.processResources.processId -ne $child.Id -or
            $before.scene -cne 'LevelList' -or $before.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {
            throw 'The isolated host changed before the folder command.'
        }
        foreach ($plugin in $provider,$browser) {
            $rows=@($before.plugins | Where-Object Id -ceq $plugin)
            if ($rows.Count -ne 1 -or $rows[0].DesiredEnabled -ne $false -or $rows[0].State -eq 2) {
                throw "Expected a disabled folder plugin before the command: $plugin"
            }
        }
        $batch=@(& $sender -GameDirectory $game -Action enable -PluginIds 'sample.local-library,tools.local-catalog' -WaitSeconds 30 -AwaitActivation)
        $batch | ConvertTo-Json -AsArray -Depth 6 | Set-Content -LiteralPath "$Out/folder-commands.json" -Encoding utf8
        if ($LASTEXITCODE -or $batch.Count -ne 2 -or ($batch.PluginId -join ',') -cne "$provider,$browser" -or
            @($batch | Where-Object { !$_.Succeeded -or $_.Receipt.sessionId -cne $batchSession }).Count) {
            throw 'Both folder plugins must acknowledge the same activation batch.'
        }
    }
    Wait-Observation $StartupTimeoutSeconds {
        $observed.selected=$s=Read-Status "$data/status.json"
        $s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and $s.diagnostics.SessionId -and
            ($s.plugins | Where-Object Id -ceq $id).State -eq 2 -and
            (Test-LocalFixtureProgress @(Read-LocalFixtureEvents $data $s.diagnostics.SessionId $tag) selected)
    } 'registered and selected LOCAL fixture'
    $startupWatch.Stop()
    [ordered]@{processId=$child.Id; waitLimitSeconds=$StartupTimeoutSeconds
        launchToSelectionMs=[Math]::Round($startupWatch.Elapsed.TotalMilliseconds,1)
        includesFolderActivation=[bool]$TestFolderActivation
    } | ConvertTo-Json | Set-Content -LiteralPath "$Out/startup.json" -Encoding utf8
    $s=$observed.selected
    $session=$s.diagnostics.SessionId
    if ($TestFolderActivation -and $session -cne $batchSession) { throw 'The LOCAL host changed after activation.' }
    if ($s.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {throw 'Wrong game build.'}
    if ($RunSong) {
        $notice=@{checked=0;returned=0}
        if ($session -cnotmatch '^[0-9]{8}T[0-9]{9}Z-[0-9a-f]{32}$') {throw 'Unexpected diagnostic session ID.'}
        $sessionLogs=Join-Path "$data/diagnostics" $session
        $fatalMessages=@('LOCAL scene handoff failed','LOCAL composition responsibility retained','LOCAL host transaction work is unconfirmed','LOCAL result page could not be verified','LOCAL result page cleanup failed','LOCAL result button failed')
        $runBudget=if ($ResultAction -ceq 'Observe') {130} else {240}
        if ($LongChart) { $runBudget+=125; $notice.last=$null }
        if ($cycling) { $runBudget=$SongCycles*210 }
        if ($TestDeferredResultMusic) { $runBudget+=21 } # Allow the probe 30 seconds for the song tail, intro and loop.
        Wait-Observation $runBudget {
            # A failed transaction cannot produce another result. Let normal
            # close flush its evidence, then run the same strict verifier.
            if (Select-String -Path "$sessionLogs/events-*.jsonl" -SimpleMatch -Pattern $fatalMessages -Quiet) {
                return $true
            }
            if ($LongChart) {
                $current=Read-Status "$data/status.json"
                if (!$current) { return $false }
                $info=$current.developer
                $perf=$current.performance
                if ($current.scene -ceq 'Level' -and $current.diagnostics.SessionId -ceq $session -and
                    $info.phase -cin 'Playing','Paused' -and $perf.CapturedAtUtc -ne $notice.last) {
                    $notice.last=$perf.CapturedAtUtc
                    $frame=@($perf.Callbacks | Where-Object { $_.Owner -ceq 'runtime' -and $_.Operation -ceq 'after-entry-total' })
                    if ($frame.Count -ne 1) {throw 'Missing or duplicate LOCAL host counter.'}
                    $row=$frame[0]
                    [ordered]@{
                        at=([datetimeoffset]$perf.CapturedAtUtc).ToString('o'); pid=$current.processResources.processId
                        session=$current.diagnostics.SessionId; collector=$perf.SessionId
                        scene=$current.scene; sceneId=$current.sceneGeneration; chart=$info.ChartId
                        run=$info.RunId; phase=$info.phase; paused=$info.Paused
                        dropped=$perf.DroppedSeriesSamples; capacity=$perf.RetainedSamplesPerSeries
                        frames=$row.TotalSamples; window=$row.WindowSamples; stalls=$row.SamplesAtLeast50Milliseconds
                        p95=$row.P95Milliseconds; p99=$row.P99Milliseconds; peak=$row.WindowMaximumMilliseconds
                    } | ConvertTo-Json -Compress | Add-Content -LiteralPath "$Out/gameplay.ndjson"
                }
            }
            $observations = @(Read-LocalFixtureEvents $data $session $tag)
            if ($testDesktop) {
                $runs=@($observations | Where-Object Kind -ceq 'running').Count
                if ($runs -gt $notice.checked) {
                    $current=Read-Status "$data/status.json"
                    if (!$current) {return $false}
                    if ($child.HasExited -or $child.Path -ine [IO.Path]::GetFullPath("$game/Rizline.exe") -or
                        $current.processResources.processId -ne $child.Id -or $current.diagnostics.SessionId -cne $session -or
                        $current.stopped -or !$testDesktop.HasPlayer([uint32]$child.Id)) {
                        throw 'The isolated desktop does not own this Unity player.'
                    }
                    if ($StandardPlayerZip) {
                        if ($current.scene -cne 'Level') { return $false }
                        if ($runs -ne $notice.checked+1) { throw 'Missed an attempt while collecting active mod evidence.' }
                        Save-PlayerModObservation $player $current $session $child.Id "playing-$runs" $Out
                    }
                    $notice.checked=$runs
                    @{pid=$child.Id;session=$session;tag=$tag;runs=$runs} | ConvertTo-Json |
                        Set-Content -LiteralPath "$Out/test-desktop.json"
                }
            }
            $ends=@($observations | Where-Object Kind -ceq 'finished')
            if ($cycling -and $ends.Count -gt $notice.returned) {
                if ($ends[-1].Line -cnotmatch 'finished matched after=') { return $true }
                if ($ends.Count -ne $notice.returned+1) { throw 'Missed a return to the song list.' }
                $current=Read-Status "$data/status.json"
                if (!$current -or $current.scene -cne 'LevelList') { return $false }
                Save-PlayerModObservation $player $current $session $child.Id "list-$($ends.Count)" $Out
                $notice.returned=$ends.Count
            }
            $ends.Count -ge $SongCycles
        } 'LOCAL request and result'
        Read-LocalFixtureEvents $data $session $tag | ForEach-Object Line |
            Tee-Object -FilePath "$Out/song.log"
        $verifyResult=$true
        if ($StandardPlayerZip -and !(Select-String -Path "$sessionLogs/events-*.jsonl" -SimpleMatch -Pattern $fatalMessages -Quiet)) {
            $expectedAttempts=if ($cycling) {$SongCycles} elseif ($TestPauseRetry) {3} else {2}
            if ($notice.checked -ne $expectedAttempts) { throw "Expected $expectedAttempts live attempts with all bundled mods." }
            Wait-Observation 25 {
                $observed.returned=Read-Status "$data/status.json"
                $observed.returned.scene -ceq 'LevelList'
            } 'stock level list after retry'
            if (!$cycling) { Save-PlayerModObservation $player $observed.returned $session $child.Id 'returned' $Out }
        }
        if ($cycling -or $TestPauseRetry -or $ResultAction -ceq 'PauseBack') {
            # Retire the test plugin's scoped window observer on the host
            # thread before requesting normal closure of the isolated player.
            $history=@(Read-LocalFixtureEvents $data $session $tag)
            if ($history.Count -and $history[-1].Line -cmatch 'finished matched after=') {
                Send-Checked disable
                Wait-Observation 20 {
                    $status=Read-Status "$data/status.json"
                    $status -and $status.processResources.processId -eq $child.Id -and
                        $status.diagnostics.SessionId -ceq $session -and $status.scene -ceq 'LevelList' -and
                        @($status.plugins | Where-Object { $_.Id -ceq $id -and $_.State -ne 2 -and
                            $_.DesiredEnabled -eq $false }).Count -eq 1
                } 'retirement of the pause probe and its background activation subscription'
            }
        }
        if ($TestLatePlayback) {
            $history=@(Read-LocalFixtureEvents $data $session $tag)
            if (!$history.Count -or !($history[-1].Line -cmatch 'finished matched after=') -or
                !($history | Where-Object Line -clike '*returned LevelList*')) { throw 'LOCAL did not return to selection.' }
            $prior=@(Read-LocalSessionLog $data $session @('Playback installation:', 'Late stock controls ', 'Playback LevelControl.Start observer attached.'))
            if ($prior.Count) { throw 'Stock preparation began before the explicit request.' }
            $before=Read-Status "$data/status.json"
            $waiting=@($before.plugins | Where-Object Id -ceq $lateId)
            if ($waiting.Count -ne 1 -or $waiting[0].State -eq 2) { throw 'Playback probe was not dormant.' }
            Send-Checked enable -PluginId $lateId
            $needle="[$lateId] Late stock controls "
            Wait-Observation 480 {
                $marks=@(Read-LocalSessionLog $data $session $needle | Where-Object Owner -ceq $lateId)
                if ($marks.Count) { $marks[-1].Message -cmatch ' (Ready|Unavailable|Error.*)$' }
            } 'stock controls after LOCAL'
            $rows=@(Read-LocalSessionLog $data $session @($needle,'Playback ','playback '))
            $rows | ForEach-Object Line | Set-Content -LiteralPath "$Out/late-playback.log" -Encoding utf8
            $stages=@($rows | Where-Object { $_.Owner -ceq $lateId -and $_.Message.StartsWith($needle) } |
                ForEach-Object { $_.Message.Substring($needle.Length) })
            $after=Read-Status "$data/status.json"
            if (!$stages.Count -or $stages[-1] -cne 'Ready' -or $stages -cnotcontains 'PreparingRuntime' -or
                $stages -ccontains 'Unavailable' -or $after.diagnostics.SessionId -cne $session -or $child.HasExited -or
                $child.Id -ne $after.processResources.processId -or $after.stopped -or
                @($after.plugins | Where-Object { $_.Id -ceq $lateId -and $_.State -eq 2 }).Count -ne 1) {
                throw "Late stock controls did not become ready in the LOCAL session. Observed $($stages -join ', ')."
            }
            [ordered]@{pid=$child.Id;session=$session;stages=$stages;plugin=$lateId} |
                ConvertTo-Json | Set-Content -LiteralPath "$Out/late-ready.json" -Encoding utf8
        }
        return
    }
    function Test-CatalogState($snapshot,[bool]$enabled) {
        if (!$snapshot -or $snapshot.stopped -or $snapshot.processResources.processId -ne $child.Id -or $snapshot.diagnostics.SessionId -cne $session) { return $false }
        $active=@()
        if ($enabled) {
            $active=@('content.local','content.local-catalog','content.local-catalog-selection')
            if ($ProbeProtection) { $active+=@('local-run-protection','judgement-identity') }
        }
        foreach ($name in 'content.local','content.local-catalog','content.local-catalog-selection','content.workshop-chart','local-run-protection','judgement-identity','ui-input') {
            $row=@($snapshot.adapterModules | Where-Object { $_.Manifest.Id -ceq "rizline.$name" })
            $expected=if($active -contains $name){1}else{5}
            if ($row.Count -ne 1 -or $row[0].State -ne $expected) { return $false }
        }
        return $true
    }
    Wait-Observation 50 {Test-CatalogState (Read-Status "$data/status.json") $true} 'on-demand module set'
    Copy-Item -LiteralPath "$data/status.json" -Destination "$Out/active.json"
    Send-Checked disable
    Wait-Observation 30 {Test-CatalogState (Read-Status "$data/status.json") $false} 'released catalog'
    Copy-Item -LiteralPath "$data/status.json" -Destination "$Out/disabled.json"
    Send-Checked enable
    Wait-Observation 50 {Test-CatalogState (Read-Status "$data/status.json") $true} 'restored catalog'
    Wait-Observation 15 { @(Read-LocalFixtureEvents $data $session $tag | Where-Object Kind -ceq 'selected').Count -eq 2 } 'two distinct enable callbacks'
    [ordered]@{session=$session;pid=$child.Id;activations=2;protection=$ProbeProtection.IsPresent;launched=$false} |
        ConvertTo-Json -Compress | Tee-Object -FilePath "$Out/catalog.json"
} catch {
    # A second error in the independent verifier must not hide the first failure.
    if ($verifyResult) { Write-Warning "LOCAL probe failed before cleanup: $($_.Exception.Message)" }
    throw
} finally {
    $snapshotError=$null
    if ($child) {
        try { Read-Status "$data/status.json" -Wait:$verifyResult -CopyTo "$Out/latest.json" }
        catch { $snapshotError=$_ }
        # A Unity scene load can delay processing a normal close request.
        # Give cleanup time to restore the fixture even if observation timed out.
        try { Close-IsolatedGame $child $game $Out -ExitWaitSeconds 120 -TestDesktop $testDesktop }
        finally { if ($testDesktop) { $testDesktop.Dispose() } }
    } elseif ($testDesktop) { $testDesktop.Dispose() }
    if (!$child -or $child.HasExited) {
        if ($lateInstalled) {
            $actual=Get-Item -LiteralPath $lateTarget
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/fixture.late-playback") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Read-Status "$lateTarget/plugin.json").id -cne $lateId) { throw 'Unexpected playback probe path.' }
            [IO.Directory]::Move($actual.FullName,"$Out/installed-late")
        }
        if ($deployed) {
            $actual=Get-Item -LiteralPath $target
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/fixture.local-catalog") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected fixture path.'}
            [IO.Directory]::Move($actual.FullName,"$Out/installed")
        }
        if ($child -or !(Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
            [IO.File]::WriteAllBytes($activation,$original)
            if ($packed) {
                Confirm-PackedFixture
                [IO.Directory]::Move($packed, "$Out/installed-song")
            }
        }
    }
    if ($session -and $child -and $child.HasExited) {
        try { Export-LocalSessionLog $data $session $Out }
        catch { Write-Warning "Cannot export the LOCAL trace: $($_.Exception.Message)" }
    }
    if ($verifyResult) {
        if ((Get-FileHash -LiteralPath $activation).Hash -cne (Get-FileHash -LiteralPath "$Out/activation.before.json").Hash -or
            (Test-Path -LiteralPath $target)) {throw 'Isolated LOCAL fixture was not restored.'}
        if ($snapshotError) { throw $snapshotError }
        $events=Join-Path "$data/diagnostics" $session
        $expectedProvider=if ($UseInstalledFolderDemo) { 'sample.local-library' } else { $id }
        $timing=@()
        if ($cycling) { $timing+=@('--song-cycles',[string]$SongCycles) }
        if ($CycleDifficulties) { $timing+='--cycle-difficulties' }
        if ($TestFolderActivation) { $timing+='--test-folder-activation' }
        if ($ResultAction -cin 'Return','RetryAndReturn') { $timing+='--test-result-page' }
        if ($ResultAction -cne 'PauseBack' -and
            (Select-String -LiteralPath "$Out/player.log" -Pattern 'TranslucentImageSource is missing' -SimpleMatch -Quiet)) {
            throw 'LevelOver has no live camera blur source.'
        }
        if ($TestResultMusic) { $timing+='--test-result-music' }
        if ($TestResultExit) { $timing+='--test-result-exit' }
        if ($TestDeferredResultMusic) { $timing+='--test-deferred-result-music' }
        if ($TestScoreCard) { $timing+='--test-score-card' }
        if ($TestPauseRetry) { $timing+='--test-pause-retry' }
        if ($TestQueuedRetry) { $timing+='--test-queued-retry' }
        if ($TestPracticePause) { $timing+='--check-text-sections' }
        if ($ObserverScore) { $timing+=@('--observer-score',$ObserverScore.ToLowerInvariant()) }
        if ($LongChart) { $timing+='--long-chart' }
        if ($DenseTail) { $timing+='--dense-tail' }
        & python -B "$PSScriptRoot/check_local_catalog.py" --events $events --session $session --provider $expectedProvider `
            --pid $child.Id --tag $tag --out $Out --result-action $ResultAction @timing
        if ($LASTEXITCODE) {throw 'LOCAL playback, result display or score isolation was not verified.'}
        if ($StandardPlayerZip) {
            if ($child.ExitCode -ne 0 -or $player.runtime -cne (Get-FileHash "$data/runtime.json").Hash) {
                throw 'Player configuration changed or the isolated game did not exit cleanly.'
            }
            $catalog=Get-Content -LiteralPath "$Out/catalog.json" -Raw | ConvertFrom-Json
            $messages=@(Read-LocalSessionLog $data $session @('Judgement analysis ','Background play armed '))
            $interruptedRun=if ($TestPauseRetry) { $catalog.pauseRetry.run } else { '' }
            $expectedRuns=if ($cycling) {$SongCycles} else {2}
            Confirm-PlayerReports $messages $catalog.runIds $interruptedRun -ExpectedRuns $expectedRuns |
                Set-Content -LiteralPath "$Out/player-reports.log" -Encoding utf8
            if ($TestPracticePause) {
                $practice=@(Read-LocalSessionLog $data $session @('Practice pause ','practice owner ','resume requested ',
                    'practice sample ','Original gameplay HUD unavailable','Original gameplay HUD cleanup failed','HUD section '))
                Confirm-PracticeReports $practice $catalog.runIds $tag $catalog.focusSamples |
                    Set-Content -LiteralPath "$Out/practice.log" -Encoding utf8
                Write-Output 'PASS Practice owns both pauses. The SDK confirmed both HUDs, pause menus and LOCAL result labels, then cleared them on return.'
            }
            Write-Output 'PASS Standard Player mod coexistence, background activation and distinct judgement reports per run.'
        }
    }
}
