#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory, [Parameter(Mandatory)][string]$Out,
      [Parameter(Mandatory)][string]$KitDirectory, [switch]$WithSettings, [switch]$AtLevelList, [switch]$OpenSettings,
      [switch]$TestSettingRestore, [switch]$WithBackgroundPlay, [switch]$UseCreator, [switch]$ShowLocalChart,
      [switch]$ContinuousSaves, [switch]$DeveloperPages, [string]$BuildRoot, [switch]$TestSharedVolume)

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')
. (Join-Path $PSScriptRoot 'LocalCatalogEvents.ps1')
if ($TestSharedVolume -and (!$UseCreator -or $TestSettingRestore -or $DeveloperPages -or
    $WithBackgroundPlay -or $ShowLocalChart -or $ContinuousSaves)) {
    throw 'Use -TestSharedVolume with -UseCreator and no other test scenario.'
}
$volumeFixture=$TestSettingRestore -or $TestSharedVolume
if ($ContinuousSaves) {
    if (!$UseCreator) { throw 'Use -ContinuousSaves with -UseCreator.' }
    . (Join-Path $PSScriptRoot 'CreatorWatch.Common.ps1')
}
$game=(Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
    throw 'Use an idle, isolated test copy outside Steam.'
}
if ($volumeFixture) { $OpenSettings=$true }
if ($DeveloperPages) {
    if (!$UseCreator -or $OpenSettings -or $ShowLocalChart) { throw 'Use -DeveloperPages with -UseCreator and an unoccupied selection page.' }
    $AtLevelList=$true
}
if ($ShowLocalChart) {
    if (!$UseCreator -or $OpenSettings) { throw 'Use -ShowLocalChart with -UseCreator and a closed settings page.' }
    $AtLevelList=$true
}
if ($OpenSettings) { $AtLevelList=$true }
if ($AtLevelList) { $WithSettings=$true }
if ($AtLevelList -or $UseCreator) {
    if ((Get-FileHash -LiteralPath "$game/GameAssembly.dll").Hash -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {
        throw 'The stock settings and Creator checks require Steam 27110683.'
    }
}
$data=Join-Path $game 'BepInEx/RizToolbox'
$activation=Join-Path $data 'activation.json'
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$make=Join-Path $kit 'New-RizMod.ps1'
$sender=Join-Path $kit 'Send-HostCommand.ps1'
$cli=Join-Path $kit 'tools/creator/riz.dll'
if ($UseCreator) {
    Assert-IsolatedSteamClient
    if (!(Test-Path -LiteralPath $cli -PathType Leaf)) { throw 'Use a complete extracted Creator package.' }
}
$id='fixture.live-reload'
$target=Join-Path $data "mods/$id"
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $Out)) { throw 'Use a fresh output and an unoccupied test ID.' }
$config=Get-Content -LiteralPath "$data/runtime.json" -Raw | ConvertFrom-Json
if ($config.mode -ine 'Developer' -or $config.enableProofPlugins) {throw 'Use Developer mode without proof plugins.'}
foreach ($p in @("$game/Rizline.exe",$activation,"$data/mods")) {
    while ($p) {
        if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path refused: $p" }
        $p=Split-Path -Parent $p
    }
}
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if ([IO.Path]::GetPathRoot($Out) -ine [IO.Path]::GetPathRoot($game)) {throw 'Keep results on the same drive as the isolated game.'}
$null=New-Item -ItemType Directory -Path $Out
# Keep fixture retirement on the game's volume. The Creator project and
# restored .NET reference packs can live on a separate build drive.
if (!$BuildRoot) { $BuildRoot=$Out }
$project=Join-Path ($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildRoot)) 'ReloadCheck'
if (Test-Path -LiteralPath $project) { throw 'Use a fresh build directory for the reload project.' }
$original=[IO.File]::ReadAllBytes($activation)
[IO.File]::WriteAllBytes("$Out/activation.before.json",$original)
$settings=Get-Content -LiteralPath $activation -Raw | ConvertFrom-Json
if ($settings.schemaVersion -ne 1 -or $settings.data.id -contains $id) {throw 'Unexpected activation history for this test ID.'}
foreach ($row in $settings.data) { $row.desiredEnabled=$false; $row.explicitlyDisabled=$true }
$settings.data=@($settings.data)+@([ordered]@{id=$id;desiredEnabled=$true;explicitlyDisabled=$false})
$browser='tools.local-catalog'
$panelId='riz.developer-panel'
if ($DeveloperPages) {
    if ((Read-Status "$data/mods/$panelId/plugin.json").id -cne $panelId) { throw 'Install the extracted Creator panel first.' }
    $settings.data=@($settings.data | Where-Object id -cne $panelId)+@(
        [ordered]@{id=$panelId;desiredEnabled=$true;explicitlyDisabled=$false})
}
if ($ShowLocalChart) {
    $provider='sample.local-library'
    $folder="$data/plugin-storage/storage/plugin-$provider/data/Charts/tide-signal"
    foreach ($file in 'song.json','chart.json','cover.png','song.wav') {
        if ((Get-FileHash -LiteralPath "$folder/$file").Hash -cne
            (Get-FileHash -LiteralPath "$kit/samples/LocalLibrary/Charts/tide-signal/$file").Hash) {
            throw "Use the installed Creator test song before opening the chart. Mismatched $file."
        }
    }
    foreach ($plugin in $provider,$browser) {
        if ((Read-Status "$data/mods/$plugin/plugin.json").id -cne $plugin) { throw "Missing Player mod $plugin." }
        $settings.data=@($settings.data | Where-Object id -cne $plugin)+@(
            [ordered]@{id=$plugin;desiredEnabled=$true;explicitlyDisabled=$false})
    }
}
$restoreId=if ($TestSharedVolume) { 'fixture.shared-volume' } else { 'fixture.settings-restore' }
$restoreTarget=Join-Path $data "mods/$restoreId"
$restoreDeployed=$false
$backgroundId='riz.background-play'
$backgroundTarget=Join-Path $data "mods/$backgroundId"
$backgroundDeployed=$false
if ($WithBackgroundPlay) {
    if (($settings.data.id -contains $backgroundId) -or (Test-Path -LiteralPath $backgroundTarget)) {
        throw 'Background play must be unoccupied in the isolated fixture.'
    }
    $settings.data+=@([ordered]@{id=$backgroundId;desiredEnabled=$false;explicitlyDisabled=$true})
}
if ($volumeFixture) {
    if (($settings.data.id -contains $restoreId) -or (Test-Path -LiteralPath $restoreTarget)) {throw 'Use an unoccupied restore fixture ID.'}
    $settings.data+=@([ordered]@{id=$restoreId;desiredEnabled=$false;explicitlyDisabled=$true})
}
$child=$null
$testDesktop=$null
$deployed=$false
$tag=[guid]::NewGuid().ToString('N')
function Invoke-CreatorProbe([string]$Label, [string[]]$Arguments) {
    & dotnet $cli @Arguments *> "$Out/creator-$Label.log"
    if ($LASTEXITCODE) { throw "Creator $Label failed. See $Out/creator-$Label.log" }
}
function Read-ReloadMessages([string]$HostSession, [string]$PluginId, [string]$Marker) {
    Read-LocalSessionLog $data $HostSession $Marker | Where-Object {
        $_.Owner -ceq $PluginId -and $_.Message.Contains($Marker)
    } | ForEach-Object Line
}
function Invoke-LiveSaves {
    $entry=Join-Path $project 'Plugin.cs'
    $contractPath=Join-Path $project 'plugin.json'
    $contract=[IO.File]::ReadAllText($contractPath)
    $final=[IO.File]::ReadAllText($entry)
    $draft=$final.Replace("$tag second","$tag draft")
    if ($draft -ceq $final) { throw 'Missing activation marker in the draft.' }
    $log=Join-Path $Out 'creator-watch.log'
    function Read-LiveCycle {
        $cycle=Read-CreatorCycle $watcher
        Add-Content -LiteralPath $log -Value $cycle
        return $cycle
    }
    $watcher=$null
    try {
        [IO.File]::WriteAllText($entry,$installedSource)
        $watcher=Start-CreatorWatch $cli $project @('--game',$game)
        $errors=$watcher.StandardError.ReadToEndAsync()
        $initial=Read-LiveCycle
        if (!$initial.Contains('No DLL change.') -or $initial.Contains('Reloaded ')) { throw 'Unexpected first reload.' }
        [IO.File]::WriteAllText($entry,'#error WatchRecovery')
        $bad=Read-LiveCycle
        if (!$bad.Contains('WatchRecovery') -or $bad.Contains('Reloaded ') -or
            (Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash -cne $before) {
            throw 'A compiler error must preserve the installed DLL.'
        }
        Wait-Observation 10 {
            $live=Read-Status "$data/status.json"
            $live -and !$live.stopped -and $live.processResources.processId -eq $child.Id -and
                $live.diagnostics.SessionId -ceq $session -and
                @($live.plugins | Where-Object { $_.Id -ceq $id -and $_.State -eq 2 -and !$_.LastError }).Count -eq 1 -and
                @(Read-ReloadMessages $session $id "$tag first").Count -eq 1
        } 'the original mod after a compiler error'
        Write-OverlappingEdits $project $draft $final
        $saved=Read-LiveCycle
        if ([regex]::Matches($saved,'Skipped outdated DLL\.').Count -ne 1 -or
            [regex]::Matches($saved,'Reloaded ').Count -ne 1 -or
            $saved.IndexOf("Reloaded $id.") -lt $saved.IndexOf('Skipped outdated DLL.')) {
            throw 'Expected one live reload after discarding the superseded build.'
        }
        Wait-Observation 20 { Read-ReloadMessages $session $id "$tag second" } 'last saved code'
        [IO.File]::WriteAllText($entry,$final)
        $same=Read-LiveCycle
        if (!$same.Contains('No DLL change.') -or $same.Contains('Reloaded ')) { throw 'Unchanged save triggered a reload.' }
        [IO.File]::WriteAllText($contractPath,$contract + ' ')
        if (!$watcher.WaitForExit(45000) -or $watcher.ExitCode -ne 1 -or
            !$errors.Result.Contains('Build failed. No DLL was deployed.') -or
            !$errors.Result.Contains('Manifest changed. Restart the watcher.')) {
            throw 'The watcher missed a compiler error or failed to stop on a contract change.'
        }
    } finally {
        if ($watcher) {
            if (!$watcher.HasExited) {
                [IO.File]::WriteAllText($contractPath,$contract + ' ')
                if (!$watcher.WaitForExit(30000)) { $watcher.Kill($true); $watcher.WaitForExit() }
            }
            $errors.Result | Set-Content -LiteralPath "$Out/creator-watch.stderr.log"
            $watcher.Dispose()
        }
        [IO.File]::WriteAllText($entry,$final)
        [IO.File]::WriteAllText($contractPath,$contract)
    }
}
function Send-Checked([string]$Action,[string]$Outcome='succeeded',[string]$PluginId=$id) {
    # Status is replaced atomically. Retry only a missing read, never a command.
    $snapshot=$null
    for ($attempt=0; $attempt -lt 20 -and !$snapshot; $attempt++) {
        $snapshot=Read-Status "$data/status.json"
        if (!$snapshot) { Start-Sleep -Milliseconds 100 }
    }
    if (!$snapshot) { throw "Status unavailable before $Action." }
    if ($child.HasExited -or $snapshot.stopped -or $snapshot.processResources.processId -ne $child.Id -or
        $snapshot.diagnostics.SessionId -cne $session) {
        throw "Session changed before $Action. Expected $($child.Id) / $session, observed $($snapshot.processResources.processId) / $($snapshot.diagnostics.SessionId). Exited $($child.HasExited)."
    }
    $r=& $sender -GameDirectory $game -Action $Action -PluginId $PluginId -ExpectedSessionId $session -WaitSeconds 20 -AwaitActivation:($Action -eq 'enable')
    $r.Receipt | ConvertTo-Json -Compress | Add-Content -LiteralPath "$Out/commands.ndjson"
    if ($r.Outcome -cne $Outcome -or $r.Receipt.sessionId -cne $session) { throw "Unexpected $Action outcome $($r.Outcome) $($r.Message)" }
}
function Wait-SettingsWithdrawal([string]$phase) {
    Wait-Observation 20 {
        $status=Read-Status "$data/status.json"
        $status -and !$status.stopped -and $status.processResources.processId -eq $child.Id -and
            $status.diagnostics.SessionId -ceq $session -and
            @($status.adapterModules | Where-Object { $_.Manifest.Id -ceq 'rizline.settings.read' -and $_.State -eq 5 }).Count -eq 1 -and
            (!$TestSharedVolume -or @($status.adapterModules | Where-Object {
                $_.Manifest.Id -ceq 'rizline.settings.override' -and $_.State -eq 5
            }).Count -eq 1)
    } "$phase settings provider withdrawal"
}
function Disable-CheckedScope([string]$ownerId) {
    Send-Checked disable -PluginId $ownerId
    Wait-Observation 20 {
        $status=Read-Status "$data/status.json"
        $scope=@($status.pluginResources | Where-Object PluginId -ceq $ownerId)
        $entry=@($status.plugins | Where-Object Id -ceq $ownerId)
        $status -and !$status.stopped -and $status.processResources.processId -eq $child.Id -and
            $status.diagnostics.SessionId -ceq $session -and $entry.Count -eq 1 -and $entry[0].State -eq 0 -and
            !$entry[0].LastError -and $scope.Count -eq 1 -and !$scope[0].Scopes -and
            !$scope[0].RetainedOwnedResources -and !$scope[0].CachedServiceViews
    } "release of $ownerId resources and scopes"
}
try {
    if ($UseCreator) { Invoke-CreatorProbe 'new' @('new',$project,'--template','mod','--id',$id) }
    else { $null=& $make -Project $project -Id $id }
    if ($ContinuousSaves) { Initialize-EditorSaveFixture $project }
    $marker='current scene'
    $source=Get-Content -LiteralPath "$project/Plugin.cs" -Raw
    if ($WithSettings) {
        $manifest=Read-Status "$project/plugin.json"
        if ($manifest.id -cne $id -or $manifest.entryType -cne 'ReloadCheck.Plugin') { throw 'Unknown template.' }
        $manifest.requiredCapabilities=@('riz.settings.changes')
        if ($AtLevelList) { $manifest.requiredCapabilities+=@('riz.lifecycle.observe','riz.navigation.menu') }
        if ($ShowLocalChart) { $manifest.requiredCapabilities+=@('riz.content.local.catalog','riz.services') }
        if ($DeveloperPages) { $manifest.requiredCapabilities+=@('riz.input.actions','riz.services','riz.ui.windows','riz.developer.inspect') }
        if ($TestSharedVolume) {
            # The first activation must be able to open the stock sliders before override is ready.
            $manifest.requiredCapabilities+=@('riz.services','riz.developer.inspect')
            $manifest | Add-Member -NotePropertyName optionalCapabilities -NotePropertyValue @('riz.settings.read','riz.settings.override') -Force
        }
        $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$project/plugin.json"
        $source=Get-Content -LiteralPath "$PSScriptRoot/settings-probe/Plugin.cs" -Raw
        if ($AtLevelList) {
            $source="#define AT_LEVEL_LIST" + [char]10 + $source.Replace('__TEST_SESSION__',$tag)
        }
        if ($ShowLocalChart) { $source="#define SHOW_LOCAL_CHART" + [char]10 + $source }
        if ($TestSharedVolume) {
            $sharedSource=(Get-Content -LiteralPath "$PSScriptRoot/settings-probe/SharedVolume.cs" -Raw).Replace('__TEST_SESSION__',$tag)
            $define="#define SHARED_VOLUME_HOST" + [char]10
            $source=$define + $source
            ($define + $sharedSource) | Set-Content -LiteralPath "$project/SharedVolume.cs" -Encoding utf8
        }
        if ($DeveloperPages) {
            $source="#define DEVELOPER_PAGES" + [char]10 + $source
            Copy-Item -LiteralPath "$PSScriptRoot/settings-probe/PanelProbe.cs" -Destination "$project/PanelProbe.cs"
        }
        $marker='__ACTIVATION__'
    }
    if (!$source.Contains($marker)) {throw 'Unknown template.'}
    $firstSource=if ($OpenSettings) { "#define OPEN_SETTINGS" + [char]10 + $source } else { $source }
    $firstSource.Replace($marker,"$tag first") | Set-Content -LiteralPath "$project/Plugin.cs"
    if ($ContinuousSaves) { $installedSource=[IO.File]::ReadAllText("$project/Plugin.cs") }
    if ($UseCreator) {
        Invoke-CreatorProbe 'install' @('install',$project,'--game',$game)
        $deployed=$true
        if ((Read-Status "$target/plugin.json").id -cne $id) { throw 'Unexpected Creator installation.' }
    } else {
        $installed=& $make -Project $project -GameDirectory $game
        $deployed=$true
        if ($installed.PluginId -cne $id) { throw 'Unexpected deployment path.' }
    }
    $source.Replace($marker,"$tag second") | Set-Content -LiteralPath "$project/Plugin.cs"
    if ($UseCreator) {
        Invoke-CreatorProbe 'pack' @('pack',$project,'--output',"$Out/expected")
        $archives=@(Get-ChildItem -LiteralPath "$Out/expected" -File -Filter "$id-*.zip")
        if ($archives.Count -ne 1) { throw 'Expected exactly one Creator archive.' }
        $archive=$archives[0].FullName
    } else { $archive=(& $make -Project $project).Archive }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,"$Out/replacement")
    $next="$Out/replacement/$id"
    $before=(Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash
    $after=(Get-FileHash -LiteralPath "$next/ReloadCheck.dll").Hash
    if ($before -eq $after -or (Get-FileHash -LiteralPath "$next/plugin.json").Hash -ne (Get-FileHash -LiteralPath "$target/plugin.json").Hash) { throw 'Expected different code under the same manifest.' }
    if ($volumeFixture) {
        $restoreProject=if ($TestSharedVolume) { Join-Path (Split-Path -Parent $project) 'SharedVolume' } else { "$Out/SettingsRestore" }
        if (Test-Path -LiteralPath $restoreProject) { throw 'Use a fresh build directory for the volume fixture.' }
        $null=& $make -Project $restoreProject -Id $restoreId -CreateOnly
        $restoreManifest=Read-Status "$restoreProject/plugin.json"
        $restoreManifest.requiredCapabilities=@('riz.settings.read','riz.settings.override','riz.lifecycle.observe')
        if ($TestSharedVolume) {
            if ($restoreManifest.entryType -cne 'SharedVolume.Plugin') { throw 'Unexpected shared volume template.' }
            $restoreManifest.requiredCapabilities+=@('riz.services','riz.developer.inspect')
            $restoreSource=$sharedSource
        } else {
            $restoreSource=(Get-Content -LiteralPath "$PSScriptRoot/settings-probe/Restore.cs" -Raw).Replace('__TEST_SESSION__',$tag)
        }
        $restoreManifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$restoreProject/plugin.json"
        $restoreSource | Set-Content -LiteralPath "$restoreProject/Plugin.cs"
        $restorePackage=& $make -Project $restoreProject -GameDirectory $game
        $restoreDeployed=$true
        if ($restorePackage.PluginId -cne $restoreId) {throw 'Unexpected restore project.'}
    }
    if ($WithBackgroundPlay) {
        $background=& $make -Project "$kit/samples/BackgroundPlay" -Id $backgroundId -GameDirectory $game -OutputDirectory "$Out/build-background"
        $backgroundDeployed=$true
        if ($background.PluginId -cne $backgroundId) {throw 'Unexpected background play project.'}
    }
    if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) {throw 'Another session started.'}
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $activation -Encoding utf8
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $launch=@('-logFile',('"' + "$Out/player.log" + '"'))
    if ($AtLevelList) { $launch+="--riztoolbox-settings-fixture=$tag" }
    if ($UseCreator) {
        Assert-IsolatedSteamClient
        $testDesktop=[RizControlProbeWindow]::new()
        $child=$testDesktop.StartReloadTest($game,"$Out/player.log",$tag,[bool]$AtLevelList)
    } else {
        $child=Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru -ArgumentList $launch
    }
    $child.Id | Set-Content -LiteralPath "$Out/pid.txt"
    $observed=@{}
    Wait-Observation 120 {
        $observed.first=$s=Read-Status "$data/status.json"
        if ($s -and !$s.stopped -and $s.processResources.processId -eq $child.Id) {
            $fixture=$s.plugins | Where-Object Id -ceq $id
            # Waiting (5) includes a reason while on-demand modules start.
            # Match the host command client, which treats only Faulted as terminal here.
            if ($fixture.State -eq 4 -or ($fixture -and !$fixture.DesiredEnabled)) {
                throw "First activation failed: $($fixture.LastError)"
            }
        }
        $s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and $s.diagnostics.SessionId -and
            $fixture.State -eq 2 -and !$fixture.LastError -and
            (Read-ReloadMessages $s.diagnostics.SessionId $id "$tag first")
    } 'first code revision'
    $s=$observed.first
    $session=$s.diagnostics.SessionId
    if ($s.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {throw 'Wrong game build.'}
    if ($volumeFixture) {
        if ($s.scene -cne 'LevelList' -or !(Read-ReloadMessages $session $id "$tag first opened-once LevelList generation=$($s.sceneGeneration) writable=4 ")) {
            throw 'The real settings page must be ready before the override probe.'
        }
        $restoreMarker=if ($TestSharedVolume) {
            "shared-volume-$tag generation=$($s.sceneGeneration) checked=4 layers=2 holders=0"
        } else { "restored-$tag generation=$($s.sceneGeneration) checked=4 writes=2 holders=0" }
        Send-Checked enable -PluginId $restoreId
        try {
            Wait-Observation 10 {Read-ReloadMessages $session $restoreId $restoreMarker} 'four-setting readback'
        } finally {
            if ($TestSharedVolume) { Disable-CheckedScope $restoreId }
            else { Send-Checked disable -PluginId $restoreId }
        }
        if ($TestSettingRestore) {
            $restoreLogs=@(Read-ReloadMessages $session $restoreId $restoreMarker)
            if ($restoreLogs.Count -ne 1) { throw 'Expected a single restore observation.' }
            $restoreLogs[0] | Set-Content -LiteralPath "$Out/restoration.log"
        }
    }
    Send-Checked reload rejected
    if ($ShowLocalChart) {
        Disable-CheckedScope $browser
        Send-Checked enable -PluginId $browser
    }
    if ($DeveloperPages) {
        Disable-CheckedScope $panelId
        Send-Checked enable -PluginId $panelId
    }
    if ((Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash -ne $before) {throw 'Unexpected file change.'}
    if ($UseCreator) {
        # Let the shipped command perform the entire live change. Independently
        # compare the deployed bytes with the author's distributable ZIP.
        if ($ContinuousSaves) { Invoke-LiveSaves }
        else { Invoke-CreatorProbe 'reload' @('dev',$project,'--once','--game',$game) }
        if ((Get-FileHash -LiteralPath "$data/creator-backups/$id/$before.dll").Hash -cne $before -or
            (Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash -cne $after -or
            (Get-FileHash -LiteralPath "$target/plugin.json").Hash -cne (Get-FileHash -LiteralPath "$next/plugin.json").Hash) {
            throw 'Unexpected Creator backup, DLL or manifest after live reload.'
        }
    } else {
        Send-Checked disable
        if ($WithSettings) { Wait-SettingsWithdrawal 'first' }
        [IO.File]::Replace("$next/ReloadCheck.dll","$target/ReloadCheck.dll","$Out/first.dll")
        Send-Checked reload
        Send-Checked enable
    }
    Wait-Observation 20 { Read-ReloadMessages $session $id "$tag second" } 'new code without restarting'
    if ($UseCreator -and !$ContinuousSaves) {
        Invoke-CreatorProbe 'unchanged' @('dev',$project,'--once','--game',$game)
        if (!(Select-String -LiteralPath "$Out/creator-unchanged.log" -SimpleMatch 'No DLL change.' -Quiet)) {
            throw 'Unchanged code was not skipped.'
        }
    }
    if ($TestSharedVolume) { Disable-CheckedScope $id }
    else { Send-Checked disable }
    if ($ShowLocalChart) { Disable-CheckedScope $browser }
    if ($DeveloperPages) {
        # The panel independently requests the reader. Disabling only the probe must
        # leave that shared service active, without keeping the probe's scopes.
        Wait-Observation 20 {
            $status=Read-Status "$data/status.json"
            $status -and !$status.stopped -and $status.processResources.processId -eq $child.Id -and
                $status.diagnostics.SessionId -ceq $session -and
                @($status.plugins | Where-Object { $_.Id -ceq $id -and $_.State -eq 0 }).Count -eq 1 -and
                @($status.pluginResources | Where-Object { $_.PluginId -ceq $id -and !$_.Scopes -and
                    !$_.RetainedOwnedResources -and !$_.CachedServiceViews }).Count -eq 1 -and
                @($status.plugins | Where-Object { $_.Id -ceq $panelId -and $_.State -eq 2 }).Count -eq 1 -and
                @($status.adapterModules | Where-Object { $_.Manifest.Id -ceq 'rizline.settings.read' -and $_.State -eq 1 }).Count -eq 1
        } 'settings reader still active for the panel'
        Disable-CheckedScope $panelId
    }
    if ($WithSettings) { Wait-SettingsWithdrawal 'second' }
    if ($WithBackgroundPlay) {
        # Renew the exclusive window owner after it has been withdrawn.
        # No focus or input messages are sent to the game.
        foreach ($round in 1,2) {
            foreach ($command in 'enable','disable') {
                Send-Checked $command -PluginId $backgroundId
                $on=$command -ceq 'enable'
                $observed=@{}
                Wait-Observation 20 {
                    $state=Read-Status "$data/status.json"
                    $row=@($state.pluginResources | Where-Object PluginId -ceq $backgroundId)
                    $plugin=@($state.plugins | Where-Object Id -ceq $backgroundId)
                    if (!$state -or $state.stopped -or $state.processResources.processId -ne $child.Id -or
                        $state.diagnostics.SessionId -cne $session -or $row.Count -ne 1 -or $plugin.Count -ne 1 -or
                        $plugin[0].LastError -or $plugin[0].DesiredEnabled -ne $on) {return $false}
                    $observed.row=$row[0]
                    if ($on) {return $plugin[0].State -eq 2 -and $row[0].Scopes -gt 0 -and $row[0].RetainedOwnedResources -gt 0}
                    $plugin[0].State -eq 0 -and !$row[0].Scopes -and !$row[0].RetainedOwnedResources -and !$row[0].CachedServiceViews
                } "background play $round $command"
                @{round=$round;action=$command;resources=$observed.row} | ConvertTo-Json -Depth 4 -Compress |
                    Add-Content -LiteralPath "$Out/background.ndjson"
            }
        }
    }
    $lines=@(Read-ReloadMessages $session $id "$tag ")
    $lines|Set-Content -LiteralPath "$Out/observations.log"
    if ($lines.Count -ne 2 -or !$lines[0].Contains("$tag first") -or !$lines[1].Contains("$tag second")) { throw 'Duplicate or missing activation message.' }
    $result=[ordered]@{session=$session;pid=$child.Id;before=$before;after=$after;activations=$lines.Count}
    if ($UseCreator) {
        if (!$testDesktop.HasPlayer($child.Id)) {throw 'Lost the isolated Unity player.'}
        $result.creator=[ordered]@{backupVerified=$true; matchesArchive=$true; unchangedSkipped=$true}
        if ($ContinuousSaves) {
            $result.creator.watch=[ordered]@{compilerErrorPreservedActive=$true; discardedDrafts=1; reloads=1; stoppedOnManifestChange=$true}
        }
    }
    if ($ShowLocalChart) {
        $events=@(Read-LocalSessionLog $data $session 'LocalCatalogProbe' | Where-Object Owner -ceq $browser)
        $events | ForEach-Object Line | Set-Content -LiteralPath "$Out/browser.log"
        $pages=@($events | Where-Object Message -clike '*LocalCatalogProbe PAGE OPENED *')
        if ($pages.Count -ne 2 -or @($lines | Where-Object { !$_.Contains(' tide-signal/easy LevelList ') }).Count -or
            @($events | Where-Object Message -cmatch '(REFUSED|FAILED)').Count) {
            throw 'The real LOCAL chart could not be opened twice without a failed request.'
        }
        foreach ($page in $pages) {
            $details=$page.Message.Substring($page.Message.IndexOf('{')) | ConvertFrom-Json
            if ($details.count -lt 1 -or $details.favoriteTab -ne $true) {throw 'Missing stock rows or favorite tab.'}
        }
        $result.localChart=[ordered]@{pageOpens=$pages.Count; staleRefusals=2; browserWithdrawals=2}
    }
    if ($DeveloperPages) {
        $generations=@(foreach ($line in $lines) {
            if ($line -cnotmatch ' panel=([1-9][0-9]*) pages=9 f10=1 LevelList ') { throw 'Missing panel generation or F10 registration.' }
            $Matches[1]
        })
        if ($generations[0] -ceq $generations[1]) { throw 'Stale service generation after panel restart.' }
        $pages=@('session','mods','capabilities','modules','ui','events','performance','dependencies','modifications','volumes')
        $actual=@(Read-LocalSessionLog $data $session 'PanelProbe ready' | Where-Object Owner -ceq $id | ForEach-Object Message)
        $expected=@(foreach ($gen in $generations) { foreach ($page in $pages) { "[$id] PanelProbe ready $gen $page" } })
        if (($actual -join '|') -cne ($expected -join '|')) { throw 'Duplicate, missing or out-of-order panel readback.' }
        $tabs=@(Read-LocalSessionLog $data $session 'PanelProbe settings' | Where-Object Owner -ceq $id | ForEach-Object Message)
        $expectedTabs=@(foreach ($gen in $generations) { "[$id] PanelProbe settings $gen riz.developer-panel/developer Attached" })
        if (($tabs -join '|') -cne ($expectedTabs -join '|')) { throw 'Missing or stale panel settings attachment.' }
        $tabs | Set-Content -LiteralPath "$Out/panel-buttons.log"
        $actual | Set-Content -LiteralPath "$Out/panel.log"
        $result.panel=[ordered]@{pages=$pages;generations=$generations;readyCount=$actual.Count;attachedButtons=$tabs.Count;f10BindingsPerInstance=1;releases=2}
    }
    if ($WithSettings) {
        $providers=@(foreach ($line in $lines) {
            if ($line -cnotmatch ' settings=4 provider=([a-f0-9]{32}) revision=[1-9][0-9]*\s*$') {
                throw 'Missing complete four-value settings report.'
            }
            $Matches[1]
        })
        if ($DeveloperPages) {
            # One or the other consumer remained active throughout the reload.
            if ($providers[0] -cne $providers[1]) {throw 'Shared settings reader restarted while still in use.'}
            $result.panel.sharedSettingsReader=$true
        } elseif ($providers[0] -ceq $providers[1]) {throw 'Stale settings provider after withdrawal.'}
        $result.providers=$providers
        if ($AtLevelList) {
            $samples=@(foreach ($line in $lines) {
                if ($line -cnotmatch ' LevelList generation=([0-9]+) writable=([0-4]) settings=4 ') { throw 'No level-list descriptor observation.' }
                [ordered]@{generation=[long]$Matches[1];writable=[int]$Matches[2]}
            })
            if ($samples[0].generation -ne $samples[1].generation) { throw 'Changed level-list scene during reload.' }
            if ($OpenSettings -and (($samples.writable -join ',') -cne '4,4' -or
                $lines[0] -cnotmatch ' first opened-once LevelList ')) {throw 'The stock opening was not observed across reload.'}
            $result.levelList=$samples
            $result.openedOnce=[bool]$OpenSettings
            $result.overrideRestored=[bool]$TestSettingRestore
            if ($TestSharedVolume) {
                # Require a single independent observation between the two reload revisions.
                $events=@(Read-LocalSessionLog $data $session @("$tag ", 'shared-volume-') | Where-Object {
                    $_.Owner -ceq $restoreId -or ($_.Owner -ceq $id -and $_.Message.Contains("$tag "))
                })
                if ($events.Count -ne 3 -or $events[0].Line -cne $lines[0] -or $events[2].Line -cne $lines[1] -or
                    $events[1].Owner -cne $restoreId -or $events[1].Message -cne "[$restoreId] $restoreMarker" -or
                    !$lines[1].Contains("$tag second LevelList ")) {
                    throw 'Expected one shared-volume observation after opening settings and before reload.'
                }
                $events[1].Line | Set-Content -LiteralPath "$Out/shared-volume.log"
                $result.sharedVolume=[ordered]@{generation=$samples[0].generation;checked=4;layers=2;holders=0}
            }
        }
    }
} finally {
    try {
        if ($child) { Close-IsolatedGame $child $game $Out -ExitWaitSeconds 120 -TestDesktop $testDesktop }
    } finally { if ($testDesktop) { $testDesktop.Dispose() } }
    if (!$child -or $child.HasExited) {
        if ($backgroundDeployed) {
            $actual=Get-Item -LiteralPath $backgroundTarget
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/riz.background-play") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected background fixture path.'}
            [IO.Directory]::Move($actual.FullName,"$Out/installed-background")
        }
        if ($restoreDeployed) {
            $actual=Get-Item -LiteralPath $restoreTarget
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/$restoreId") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected restore fixture path.'}
            [IO.Directory]::Move($actual.FullName,"$Out/installed-restore")
        }
        if ($deployed) {
            $actual=Get-Item -LiteralPath $target
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/fixture.live-reload") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected fixture path.'}
            [IO.Directory]::Move($actual.FullName,"$Out/installed")
        }
        if (!(Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
            [IO.File]::WriteAllBytes($activation,$original)
            if ((Get-FileHash $activation).Hash -ne (Get-FileHash "$Out/activation.before.json").Hash) {
                throw 'Failed to restore activation settings.'
            }
        }
    }
}
if (!$child.HasExited -or $child.ExitCode -ne 0 -or (Test-Path -LiteralPath $target) -or
    ($restoreDeployed -and (Test-Path -LiteralPath $restoreTarget)) -or
    (Get-FileHash -LiteralPath $activation).Hash -cne (Get-FileHash -LiteralPath "$Out/activation.before.json").Hash) {
    throw 'A clean exit and complete fixture restoration are required.'
}
$result | ConvertTo-Json -Depth 6 -Compress | Tee-Object -FilePath "$Out/reload.json"
