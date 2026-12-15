#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$IsolatedGameDirectory, [Parameter(Mandatory)][string]$Out,
      [Parameter(Mandatory)][string]$KitDirectory, [switch]$WithSettings)

$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'IsolatedGame.Common.ps1')
$game=(Resolve-Path -LiteralPath $IsolatedGameDirectory).Path
if ($game -match '[\\/]steamapps[\\/]common[\\/]' -or (Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
    throw 'Use an idle, isolated test copy outside Steam.'
}
$data=Join-Path $game 'BepInEx/RizToolbox'
$activation=Join-Path $data 'activation.json'
$kit=(Resolve-Path -LiteralPath $KitDirectory).Path
$make=Join-Path $kit 'New-RizMod.ps1'
$sender=Join-Path $kit 'Send-HostCommand.ps1'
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
$project=Join-Path $Out 'ReloadCheck'
$original=[IO.File]::ReadAllBytes($activation)
[IO.File]::WriteAllBytes("$Out/activation.before.json",$original)
$settings=Get-Content -LiteralPath $activation -Raw | ConvertFrom-Json
if ($settings.schemaVersion -ne 1 -or $settings.data.id -contains $id) {throw 'Unexpected activation history for this test ID.'}
foreach ($row in $settings.data) { $row.desiredEnabled=$false; $row.explicitlyDisabled=$true }
$settings.data=@($settings.data)+@([ordered]@{id=$id;desiredEnabled=$true;explicitlyDisabled=$false})
$child=$null
$deployed=$false
$tag=[guid]::NewGuid().ToString('N')
function Send-Checked([string]$Action,[string]$Outcome='succeeded') {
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
    $r=& $sender -GameDirectory $game -Action $Action -PluginId $id -WaitSeconds 20 -AwaitActivation:($Action -eq 'enable')
    $r.Receipt | ConvertTo-Json -Compress | Add-Content -LiteralPath "$Out/commands.ndjson"
    if ($r.Outcome -cne $Outcome -or $r.Receipt.sessionId -cne $session) { throw "Unexpected $Action outcome $($r.Outcome) $($r.Receipt.errorMessage)" }
}
function Wait-SettingsWithdrawal([string]$phase) {
    Wait-Observation 20 {
        $status=Read-Status "$data/status.json"
        $status -and !$status.stopped -and $status.processResources.processId -eq $child.Id -and
            $status.diagnostics.SessionId -ceq $session -and
            @($status.adapterModules | Where-Object { $_.Manifest.Id -ceq 'rizline.settings.read' -and $_.State -eq 5 }).Count -eq 1
    } "$phase settings provider withdrawal"
}
try {
    $null=& $make -Project $project -Id $id
    $marker='current scene'
    $source=Get-Content -LiteralPath "$project/Plugin.cs" -Raw
    if ($WithSettings) {
        $manifest=Read-Status "$project/plugin.json"
        if ($manifest.id -cne $id -or $manifest.entryType -cne 'ReloadCheck.Plugin') { throw 'Unknown template.' }
        $manifest.requiredCapabilities=@('riz.settings.changes')
        $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$project/plugin.json"
        $source=Get-Content -LiteralPath "$PSScriptRoot/settings-probe/Plugin.cs" -Raw
        $marker='__ACTIVATION__'
    }
    if (!$source.Contains($marker)) {throw 'Unknown template.'}
    $source.Replace($marker,"$tag first") | Set-Content -LiteralPath "$project/Plugin.cs"
    $installed=& $make -Project $project -GameDirectory $game
    $deployed=$true
    if ($installed.PluginId -cne $id) { throw 'Unexpected deployment path.' }
    $source.Replace($marker,"$tag second") | Set-Content -LiteralPath "$project/Plugin.cs"
    $replacement=& $make -Project $project
    [IO.Compression.ZipFile]::ExtractToDirectory($replacement.Archive,"$Out/replacement")
    $next="$Out/replacement/$id"
    $before=(Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash
    $after=(Get-FileHash -LiteralPath "$next/ReloadCheck.dll").Hash
    if ($before -eq $after -or (Get-FileHash -LiteralPath "$next/plugin.json").Hash -ne (Get-FileHash -LiteralPath "$target/plugin.json").Hash) { throw 'Expected different code under the same manifest.' }
    if (Get-Process -Name Rizline -ErrorAction SilentlyContinue) {throw 'Another session started.'}
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $activation -Encoding utf8
    $env:SteamAppId='2272590'
    $env:SteamGameId='2272590'
    $child=Start-Process -FilePath "$game/Rizline.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru -ArgumentList @('-logFile',('"' + "$Out/player.log" + '"'))
    $child.Id | Set-Content -LiteralPath "$Out/pid.txt"
    Wait-Observation 120 {
        $s=Read-Status "$data/status.json"
        $s -and !$s.stopped -and $s.processResources.processId -eq $child.Id -and $s.diagnostics.SessionId -and
            ($s.plugins | Where-Object Id -ceq $id).State -eq 2 -and
            (Select-String -LiteralPath "$data/toolbox.log" -SimpleMatch "$tag first" -Quiet)
    } 'first code revision'
    $s=Read-Status "$data/status.json"
    $session=$s.diagnostics.SessionId
    if ($s.gameBuild.Fingerprint -ine '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba') {throw 'Wrong game build.'}
    Send-Checked reload rejected
    Send-Checked disable
    if ($WithSettings) { Wait-SettingsWithdrawal 'first' }
    if ((Get-FileHash -LiteralPath "$target/ReloadCheck.dll").Hash -ne $before) {throw 'Unexpected file change.'}
    [IO.File]::Replace("$next/ReloadCheck.dll","$target/ReloadCheck.dll","$Out/first.dll")
    Send-Checked reload
    Send-Checked enable
    Wait-Observation 20 { Select-String -LiteralPath "$data/toolbox.log" -SimpleMatch "$tag second" -Quiet } 'new code without restarting'
    Send-Checked disable
    if ($WithSettings) { Wait-SettingsWithdrawal 'second' }
    $lines=@(Select-String -LiteralPath "$data/toolbox.log" -SimpleMatch $tag | ForEach-Object Line)
    $lines|Set-Content -LiteralPath "$Out/observations.log"
    if ($lines.Count -ne 2 -or !$lines[0].Contains("$tag first") -or !$lines[1].Contains("$tag second")) { throw 'Duplicate or missing activation message.' }
    $result=[ordered]@{session=$session;pid=$child.Id;before=$before;after=$after;activations=$lines.Count}
    if ($WithSettings) {
        $providers=@(foreach ($line in $lines) {
            if ($line -cnotmatch ' settings=4 provider=([a-f0-9]{32}) revision=[1-9][0-9]*\s*$') {
                throw 'Missing complete four-value settings report.'
            }
            $Matches[1]
        })
        if ($providers[0] -ceq $providers[1]) {throw 'Stale settings provider after withdrawal.'}
        $result.providers=$providers
    }
    $result | ConvertTo-Json -Compress | Tee-Object -FilePath "$Out/reload.json"
} finally {
    if ($child) { Close-IsolatedGame $child $game $Out }
    if (!$child -or $child.HasExited) {
        if ($deployed) {
            $actual=Get-Item -LiteralPath $target
            if ($actual.FullName -ine [IO.Path]::GetFullPath("$game/BepInEx/RizToolbox/mods/fixture.live-reload") -or
                ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected fixture path.'}
            [IO.Directory]::Move($actual.FullName,"$Out/installed")
        }
        if ($child -or !(Get-Process -Name Rizline -ErrorAction SilentlyContinue)) {
            [IO.File]::WriteAllBytes($activation,$original)
            if ((Get-FileHash $activation).Hash -ne (Get-FileHash "$Out/activation.before.json").Hash) {
                throw 'Failed to restore activation settings.'
            }
        }
    }
}
