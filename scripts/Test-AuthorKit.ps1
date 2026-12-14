#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ArchivePath, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Select a fresh kit test directory.' }
$kit=Join-Path $out 'isolated kit'
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $ArchivePath).Path, $kit)
$game=Join-Path $out 'test game'
$null=[IO.Directory]::CreateDirectory("$game/BepInEx/plugins/RizToolbox")
[IO.File]::WriteAllText("$game/BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll", 'fixture')
function Check-Archive($Mod, [string]$Name) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Mod.Archive)
    try {
        $files=@($zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
        if ($files -cnotcontains "$($Mod.PluginId)/$Name.dll" -or $files -cnotcontains "$($Mod.PluginId)/plugin.json" -or
            @($files | Where-Object { $_ -match 'RizToolbox\..*\.dll$|\.pdb$|\.cs$' }).Count) { throw "Wrong mod payload for $Name." }
    } finally { $zip.Dispose() }
    Write-Output "PASS $($Mod.PluginId) independent SDK archive"
}
$make=Join-Path $kit 'New-RizMod.ps1'
$plugin=& $make -Project "$out/StarChart" -Id demo.star-chart -GameDirectory $game
Check-Archive $plugin StarChart
if (!(Test-Path -LiteralPath "$game/BepInEx/RizToolbox/mods/demo.star-chart/StarChart.dll")) { throw 'Mod deployment failed.' }
try { & $make -Project "$out/StarChart" -GameDirectory $game; throw 'Overwrote an installed mod.' }
catch { if ($_.Exception.Message -notlike 'Mod already exists*') { throw } }
$song=& $make -Project "$out/SeaGlass" -Id demo.sea-glass -Template riz-song
Check-Archive $song SeaGlass
foreach ($name in 'LiveInfo','JudgementAnalysis','HookMonitor','PlayKeys','SongBrowser','Theme') {
    $plugin=& $make -Project "$kit/samples/$name"
    Check-Archive $plugin $name
}
