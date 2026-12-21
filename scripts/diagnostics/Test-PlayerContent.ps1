#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$IsolatedGameDirectory,
    [Parameter(Mandatory)][string]$KitDirectory,
    [Parameter(Mandatory)][string]$PlayerZip,
    [Parameter(Mandatory)][string]$Fixtures,
    [Parameter(Mandatory)][string]$Out
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/IsolatedGame.Common.ps1"
. "$PSScriptRoot/LocalCatalogEvents.ps1"
$game=(Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
$data=Join-Path $game 'BepInEx/RizToolbox'
$activation=Join-Path $data 'activation.json'
$theme=Join-Path $data 'plugin-storage/storage/plugin-basic.theme'
$Fixtures=(Resolve-Path -LiteralPath $Fixtures).Path
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$flow='fixture.player-flow'
$sample='fixture.inbox-sample'
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Process Rizline -ErrorAction SilentlyContinue) -or
    (Test-Path -LiteralPath $Out) -or [IO.Path]::GetPathRoot($game) -ine [IO.Path]::GetPathRoot($Out) -or
    $Out.StartsWith($game+'\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use a closed isolated LOCAL installation and a fresh output on the same drive, outside the game.'
}
function Assert-PlainPath([string]$file) {
    while ($file) {
        if ((Test-Path -LiteralPath $file) -and ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Linked fixture path: $file."
        }
        $file=Split-Path -Parent $file
    }
}
foreach ($path in @($Out,$activation,$theme,"$data/mods","$data/Inbox","$data/package-receipts","$data/package-requests","$game/Rizline.exe")) {
    Assert-PlainPath $path
}
$conf=Read-Status "$data/runtime.json"
$manifest=Read-Status "$Fixtures/fixtures.json"
if ($conf.mode -cne 'Standard' -or $conf.enableProofPlugins -or $conf.fullAuditEachTick -or
    $manifest.tag -cnotmatch '^[a-f0-9]{32}$' -or (Get-FileHash "$PSScriptRoot/player-content/Plugin.cs").Hash -cne $manifest.sourceSha256 -or
    ($manifest.archives.name -join ',') -cne 'flow,first,second,cyan,pink') {throw 'Use Standard mode and freshly built fixtures.'}
$tag=$manifest.tag
$settings=Read-Status $activation
if ($settings.schemaVersion -ne 1 -or $settings.data.id -contains $flow -or $settings.data.id -contains $sample -or
    @($settings.data|Where-Object {$_.id -in 'sample.local-library','tools.local-catalog' -and $_.desiredEnabled}).Count -ne 2 -or
    @($settings.data|Where-Object {$_.id -eq 'basic.theme' -and !$_.desiredEnabled}).Count -ne 1) {throw 'Use default Player activation.'}
foreach ($file in @($theme,"$data/mods/$flow","$data/mods/$sample","$data/mods/riz.developer-panel","$data/Inbox/first.zip","$data/Inbox/second.zip")) {
    if (Test-Path -LiteralPath $file) {throw "Fixture path occupied: $file."}
}
foreach ($file in 'song.json','chart.json','cover.png','song.wav') {
    if ((Get-FileHash "$data/plugin-storage/storage/plugin-sample.local-library/data/Charts/tide-signal/$file").Hash -cne
        (Get-FileHash "$KitDirectory/samples/LocalLibrary/Charts/tide-signal/$file").Hash) {throw "Use the matching Tide Signal sample: $file."}
}
foreach ($row in $manifest.archives) {
    if ((Get-FileHash "$Fixtures/$($row.name).zip").Hash -cne $row.sha256) {throw 'Changed fixture ZIP.'}
}
Assert-IsolatedSteamClient
$null=New-Item -ItemType Directory -Path $Out
Copy-Item -LiteralPath $activation -Destination "$Out/activation.before.json"
$runtimeHash=(Get-FileHash "$data/runtime.json").Hash
$null=[Reflection.Assembly]::LoadFrom((Resolve-Path "$KitDirectory/tools/creator/RizToolbox.Installation.dll").Path)
$bundle=[RizToolbox.Installation.PlayerBundle]::new([IO.File]::OpenRead((Resolve-Path -LiteralPath $PlayerZip).Path))
$installer=[RizToolbox.Installation.PlayerInstaller]::new($bundle)
function Read-Flow {
    $s=Read-Status "$data/status.json"
    if (!$s -or $s.stopped -or $s.processResources.processId -ne $child.Id) { return }
    if ($s.runtime.Mode -cne 'Standard' -or $s.runtime.EnableProofPlugins -or !$s.runtime.IsValid -or
        $s.gameBuild.Fingerprint -ine $bundle.Manifest.GameAssemblySha256 -or $s.developer) {throw 'Not a supported Player session.'}
    $lines=@(Read-LocalSessionLog $data $s.diagnostics.SessionId $tag|Where-Object Owner -ceq $flow|ForEach-Object Message)
    $failure=$lines | Where-Object { $_.Contains("$tag FAILED ") }
    if ($failure) {throw ($failure -join ' ')}
    $plugin=$s.plugins | Where-Object Id -ceq $flow
    if ($plugin.State -eq 4) { throw "Fixture failed: $($plugin.LastError)" }
    [pscustomobject]@{snapshot=$s;messages=$lines}
}
function Invoke-PlayerRound([string]$action,[string]$prior,[string]$next) {
    if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) {throw 'Another game session is running.'}
    Assert-IsolatedSteamClient
    $dir=Join-Path $Out $action
    $null=New-Item -ItemType Directory -Path $dir
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $testDesktop=[RizControlProbeWindow]::new()
    $child=$null
    try {
        $child=$testDesktop.StartReloadTest($game,"$dir/player.log",$tag,$true)
        $child.Id|Set-Content "$dir/pid.txt"
        if ($action -eq 'Import') {
            Wait-Observation 135 { (Read-Flow).messages -like "*$tag theme cyan *" } 'two verified menu colors'
            $s=(Read-Flow).snapshot
            $reply=& "$PSScriptRoot/../Send-HostCommand.ps1" -GameDirectory $game -Action disable -PluginId 'basic.theme' -ExpectedSessionId $s.diagnostics.SessionId -WaitSeconds 25
            if (!$reply.Succeeded -or $reply.Receipt.sessionId -cne $s.diagnostics.SessionId -or
                $reply.Receipt.pluginState -cne 'Disabled') {throw 'Theme disable refused.'}
            $reply.Receipt | ConvertTo-Json -Depth 4 | Set-Content "$dir/theme-disable.json"
        }
        Wait-Observation 120 { (Read-Flow).messages -like "*$tag complete $action" } "Player $action"
        $observed=Read-Flow
        $s=$observed.snapshot
        $session=$s.diagnostics.SessionId
        if (!$session -or !$testDesktop.HasPlayer($child.Id) -or
            @($s.plugins|Where-Object {$_.Id -ceq $flow -and $_.State -eq 2}).Count -ne 1) {throw 'Lost the live Player fixture.'}
        $localEvidence=$null
        if ($action -eq 'Import') {
            Wait-Observation 20 {
                $live=Read-Flow
                $events=@(Read-LocalSessionLog $data $session @('LocalCatalogProbe PAGE OPENED','LocalCatalogProbe SELECTED') |
                    Where-Object Owner -ceq 'tools.local-catalog')
                $live.snapshot.scene -ceq 'LevelList' -and $live.snapshot.diagnostics.SessionId -ceq $session -and
                    ($events.Message -clike '*LocalCatalogProbe SELECTED *') -and ($events.Message -clike '*LocalCatalogProbe PAGE OPENED *')
            } 'stock LOCAL card'
            $events=@(Read-LocalSessionLog $data $session @('LocalCatalogProbe PAGE OPENED','LocalCatalogProbe SELECTED') |
                Where-Object Owner -ceq 'tools.local-catalog')
            $selection=@($events.Message -clike '*LocalCatalogProbe SELECTED *')
            $page=@($events.Message -clike '*LocalCatalogProbe PAGE OPENED *')
            if ($selection.Count -ne 1 -or $page.Count -ne 1) { throw 'Expected one stock LOCAL selection and page.' }
            $card=($selection[0] -csplit 'LocalCatalogProbe SELECTED ',2)[1] | ConvertFrom-Json
            $tab=($page[0] -csplit 'LocalCatalogProbe PAGE OPENED ',2)[1] | ConvertFrom-Json
            $selectedTheme=(Read-Status "$theme/data/Themes/index.json").selected
            if ($card.Song.Namespace -cne 'sample.local-library' -or $card.Song.Id -cne 'tide-signal' -or
                $card.chart -cne 'easy' -or $card.IsCurrent -ne $true -or $tab.count -ne 1 -or $tab.favoriteTab -ne $true -or
                $selectedTheme -cne 'flow-cyan') {throw 'Unexpected chart, stock LOCAL tab or persisted theme.'}
            $localEvidence=[ordered]@{card=$card;page=$tab;selectedTheme=$selectedTheme}
            $colors=@($observed.messages|Where-Object { $_ -clike "*$tag theme *" })
            if ($colors.Count -ne 3 -or $colors[0] -cnotmatch 'theme pink (game.menu/button/-?\d+/color)$' -or
                !$colors[1].EndsWith("theme cyan $($Matches[1])") -or !$colors[2].EndsWith("theme restored $($Matches[1])") -or
                @($observed.messages -like "*$tag chart tide-signal easy").Count -ne 1) {throw 'Incomplete theme or LOCAL evidence.'}
        }
        $observed.messages | Set-Content -LiteralPath "$dir/observations.log"
        $pending=$installer.Catalog($game)
        $request=@($pending.Pending | Where-Object { $_.RequestedBy -ceq $flow -and $_.Target.Id -cne $flow })
        if ($request.Count -ne 1 -or $request[0].Change.ToString() -cne $action -or
            @($observed.messages -like "*$tag pending $action $($request[0].Id.ToString('N'))").Count -ne 1) {throw 'Unexpected proposal.'}
        $request=$request[0]
        $sampleFile="$data/mods/$sample/plugin.json"
        if (($prior -and ((Read-Status $sampleFile).version -cne $prior -or
                @($s.plugins | Where-Object {$_.Id -ceq $sample -and $_.State -eq 2}).Count -ne 1)) -or
            (!$prior -and (Test-Path -LiteralPath $sampleFile))) {throw 'Installation changed before review or the prior sample did not run.'}
    } finally {
        try { if ($child) {Close-IsolatedGame $child $game $dir -ExitWaitSeconds 120 -TestDesktop $testDesktop} }
        finally { $testDesktop.Dispose() }
    }
    if (!$child.HasExited -or $child.ExitCode -ne 0 -or (Get-Process Rizline -ErrorAction SilentlyContinue)) {throw 'Expected a clean isolated exit.'}
    $review=$installer.Review($game,$request)
    if ($review.Request -ne $request -or ($next -and ($review.Archive.Id -cne $sample -or !$review.Archive.IsMod -or
        $review.Archive.ModVersion.ToString() -cne $next -or $review.Archive.Sha256 -ine
        ($manifest.archives|Where-Object { "$($_.name).zip" -ceq $request.Archive.Name }).sha256)) -or
        ($prior -and $request.Target.Id -cne $sample)) {throw 'Unexpected installer review.'}
    $null=$installer.ApplyConfirmed($game,$review)
    $applied=$installer.Catalog($game)
    $managed=@($applied.ManagedMods | Where-Object Id -ceq $sample)
    if ($applied.Pending.Id -contains $request.Id -or
        ($next -and ($managed.Count -ne 1 -or $managed[0].Version.ToString() -cne $next -or (Read-Status $sampleFile).version -cne $next)) -or
        (!$next -and ($managed.Count -or (Test-Path -LiteralPath $sampleFile)))) {throw 'Incorrect installed package after approval.'}
    [ordered]@{session=$session;action=$action;exitCode=$child.ExitCode;prior=$prior;next=$next;request=$request.Id;
        playerFingerprint=$bundle.Fingerprint;managerSha256=$managerHash;local=$localEvidence;observations=$observed.messages} |
        ConvertTo-Json -Depth 6 | Set-Content "$dir/result.json"
    Write-Output "PASS Standard Player $action $session"
}

$started=$false
function Restore-PlayerFixtures {
    if (Get-Process Rizline -ErrorAction SilentlyContinue) {throw 'Keep the fixture intact while the game is running.'}
    $end=$installer.Catalog($game)
    $items=@($theme,"$data/mods/$flow","$data/mods/$sample","$data/Inbox/first.zip","$data/Inbox/second.zip",
        "$data/package-receipts/$flow.json","$data/package-receipts/$sample.json")
    foreach ($entry in $end.Pending) {
        if ($entry.RequestedBy -cne $flow) {throw 'Unrelated request in fixture.'}
        $items+="$data/package-requests/$($entry.Id.ToString('N')).json"
    }
    # All of these paths were unoccupied before the test. Keep them for review
    # even when a game or installer check failed halfway through.
    foreach ($file in $items) {
        if (!(Test-Path -LiteralPath $file)) {continue}
        Assert-PlainPath $file
        $src=(Get-Item -LiteralPath $file -Force).FullName
        $local=[IO.Path]::GetRelativePath($data,$src)
        $dest=[IO.Path]::GetFullPath("$Out/retired/$local")
        if (!$src.StartsWith([IO.Path]::GetFullPath($data)+'\',[StringComparison]::OrdinalIgnoreCase) -or
            !$dest.StartsWith($Out+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $dest)) {throw 'Unexpected fixture paths.'}
        Assert-PlainPath $dest
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        Move-Item -LiteralPath $src -Destination $dest
    }
    Assert-PlainPath $activation
    Copy-Item -LiteralPath $activation -Destination "$Out/activation.after.json"
    [IO.File]::WriteAllBytes($activation,[IO.File]::ReadAllBytes("$Out/activation.before.json"))
    if ((Get-FileHash $activation).Hash -cne (Get-FileHash "$Out/activation.before.json").Hash) {throw 'Activation restore failed.'}
}
try {
    $status=$installer.InspectForMaintenance($game)
    $managerHash=(Get-FileHash "$data/mods/riz.mod-manager/ModManager.dll").Hash
    $catalog=$installer.Catalog($game)
    if (!$status.Supported -or !$status.Installed -or $status.NeedsRecovery -or $status.ActivationError -or $status.Running -or
        $status.MaintenanceBlock -or $status.RepairFiles.Count -or
        $status.Fingerprint -ine $bundle.Fingerprint -or $bundle.Manifest.Variant -cne 'LOCAL' -or
        $catalog.Archives.Count -or $catalog.ManagedMods.Count -or $catalog.Pending.Count -or $catalog.Skipped) {
        throw 'Use a matching, clean, isolated LOCAL Player with no prior inbox or managed packages.'
    }
    $started=$true
    foreach ($name in 'cyan','pink','flow') {
        $item=[RizToolbox.Installation.PlayerInstaller]::PreviewImport($game,"$Fixtures/$name.zip")
        if ($name -eq 'flow') {
            if (!$item.IsMod -or $item.Id -cne $flow) { throw 'Unexpected test mod.' }
        } elseif (!$item.IsTheme -or $item.Id -cne "flow-$name") { throw 'Unexpected test theme.' }
        $null=$installer.Import($game,$item)
    }
    $null=[IO.Directory]::CreateDirectory("$data/Inbox")
    foreach ($file in 'first.zip','second.zip') { [IO.File]::Copy("$Fixtures/$file","$data/Inbox/$file") }
    Invoke-PlayerRound Import '' '0.1.0'
    Invoke-PlayerRound Update '0.1.0' '0.2.0'
    Invoke-PlayerRound Remove '0.2.0' ''
    $pending=$installer.Catalog($game).Pending
    if ($pending.Count -ne 1 -or $pending[0].Target.Id -cne $flow -or $pending[0].Change.ToString() -cne 'Remove' -or
        $pending[0].RequestedBy -cne $flow) {throw 'Unexpected fixture removal request.'}
    $null=$installer.ApplyConfirmed($game,$installer.Review($game,$pending[0]))
    $end=$installer.Catalog($game)
    if ($end.Pending.Count -or $end.ManagedMods.Count -or $end.Skipped -or (Get-FileHash "$data/runtime.json").Hash -cne $runtimeHash) {
        throw 'Pending package, stale receipt or changed runtime.'
    }
} finally {
    try { if ($started) { Restore-PlayerFixtures } }
    finally { $bundle.Dispose() }
}
