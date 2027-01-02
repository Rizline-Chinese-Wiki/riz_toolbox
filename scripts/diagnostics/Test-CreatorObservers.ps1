#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,
      [Parameter(Mandatory)][string]$OutputDirectory,
      [Parameter(Mandatory)][string]$BepDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $root) {throw 'Use a fresh output directory.'}
$null = New-Item -Path $root -ItemType Directory
$cli = Join-Path $KitDirectory 'tools/creator/riz.dll'
$observer = Join-Path $root 'Signal'
$sdk = Join-Path $root 'Companion'
$manifest = Join-Path $observer 'plugin.json'
$script:checks = 0
function Assert-ObserverCheck([bool]$Condition,[string]$Reason) {
    if (!$Condition) {throw $Reason}
    $script:checks++
}
function Invoke-ObserverProject([string[]]$Options,[string]$Expected,[switch]$Reject) {
    $PSNativeCommandUseErrorActionPreference = $false
    $lines = @(& dotnet $cli @Options 2>&1)
    $code = $LASTEXITCODE
    $text = $lines -join [Environment]::NewLine
    Assert-ObserverCheck ((($code -eq 0) -ne $Reject.IsPresent) -and $text.Contains($Expected)) "Unexpected exit $code for $Options. $text"
    return $text
}
$prior = $env:RIZ_GAME
try {
    $env:RIZ_GAME = Join-Path $root 'do not touch'
    $null = Invoke-ObserverProject @('new',$observer,'--template','be789','--id','creator.signal') 'Created'
    $null = Invoke-ObserverProject @('check',$observer) 'Manifest only.'
    $null = Invoke-ObserverProject @('check',$observer,'--from',$BepDirectory) 'Verified be.789'
    Assert-ObserverCheck (!(Test-Path "$observer/obj")) 'Checking a manifest must not run MSBuild.'
    $null = Invoke-ObserverProject @('install',$observer) 'Player installation' -Reject
    $null = Invoke-ObserverProject @('dev',$observer,'--from',$BepDirectory) 'Player installation' -Reject
    $null = Invoke-ObserverProject @('dev',$observer,'--offline','--game',$env:RIZ_GAME) 'Use --from with dev' -Reject
    $null = Invoke-ObserverProject @('build',$observer) 'Use --from' -Reject
    $null = Invoke-ObserverProject @('new',$sdk,'--template','mod','--id','creator.companion') 'Created'
    $null = Invoke-ObserverProject @('dev',$sdk,'--offline','--with',$observer) 'Use --with for an offline SDK preview' -Reject
    $null = Invoke-ObserverProject @('dev',$sdk,'--offline','--preview','--with',$observer) 'Preview requires an ordinary SDK project.' -Reject
    $old = [IO.File]::ReadAllText($manifest)
    foreach ($case in @(
        @{Before='"targetSteamBuildId": 27110683'; After='"targetSteamBuildId": 27110684'; Expected='Steam 27110683'},
        @{Before='"reloadable": false'; After='"reloadable": true'; Expected='isolated scoring'},
        @{Before='"nativeDependencies": []'; After='"nativeDependencies": ["Other.dll"]'; Expected='file and sha256'},
        @{Before='"scorePolicy": "isolated"'; After='"scorePolicy": "normal"'; Expected='isolated scoring'},
        @{Before='"riz.observer.sessions"'; After='"missing.mod"'; Expected='missing.mod'},
        @{Before='"version": "1.0.0"'; After='"version": "1.0.0","version":"2.0.0"'; Expected='duplicate field'}
    )) {
        [IO.File]::WriteAllText($manifest, $old.Replace($case.Before,$case.After))
        $null = Invoke-ObserverProject @('check',$observer) $case.Expected -Reject
    }
    [IO.File]::WriteAllText($manifest,$old)
    $wrong = Join-Path $root 'wrong/BepInEx'
    $null = [IO.Directory]::CreateDirectory("$wrong/core")
    [IO.File]::WriteAllText("$wrong/core/BepInEx.Core.dll", 'wrong')
    $null = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$wrong) 'be.789 版本' -Reject
    Assert-ObserverCheck (!(Test-Path "$observer/obj")) 'Invalid sources must not start compilation.'

    # The same game data must reach both the loaded SDK package and the real BasePlugin.
    [IO.File]::WriteAllText("$sdk/Plugin.cs", @'
using RizToolbox.Sdk;
namespace Companion;
public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        ctx.Events.Subscribe<RunStarted>(start =>
        {
            var state = ctx.Game.GetSnapshot().OrThrow();
            if (state.RunId != start.RunId || state.SessionId != start.SessionId || !state.IsPlaying ||
                state.Revision != start.Revision || state.SceneGeneration != start.SceneGeneration)
                throw new InvalidOperationException("Mismatched snapshot");
            ctx.Log.Log(LogLevel.Info, "SDK started " + start.RunId);
        });
        ctx.Events.Subscribe<RunFinished>(end =>
            ctx.Log.Log(LogLevel.Info, $"SDK finished {end.RunId}: {end.Score}"));
    }
}
'@)
    $log = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory,'--with',$sdk) 'Completed 2 synthetic runs.'
    $restore = Get-Content -Raw -LiteralPath "$observer/obj/project.assets.json" | ConvertFrom-Json -AsHashtable
    $companionRestore = Get-Content -Raw -LiteralPath "$sdk/obj/project.assets.json" | ConvertFrom-Json -AsHashtable
    $cachePath = [IO.Path]::TrimEndingDirectorySeparator($restore.project.restore.packagesPath)
    $companionCache = [IO.Path]::TrimEndingDirectorySeparator($companionRestore.project.restore.packagesPath)
    Assert-ObserverCheck ($cachePath -ceq $companionCache -and (Split-Path $cachePath -Leaf) -cmatch '^riz-feed-[a-f0-9]{12}$') 'The observer and its SDK companion must share one SDK-specific restore.'
    $config = (Resolve-Path -LiteralPath "$KitDirectory/NuGet.Config").Path
    Assert-ObserverCheck ($restore.project.restore.configFilePaths -contains $config) 'Did not use the Creator package source mapping.'
    Assert-ObserverCheck ($restore.project.restore.sources.Contains('https://api.nuget.org/v3/index.json')) 'Cannot restore missing .NET reference packs.'
    foreach ($line in 'Loaded SDK mod: creator.companion','Settings loaded, ShowScore=False.',
            'Scene 1 InLevel','Scene 4 LevelList','My observer started offline-1','SDK started offline-1',
            'My observer finished offline-1: 400000','SDK finished offline-1: 400000',
            'My observer started offline-2','SDK started offline-2',
            'My observer finished offline-2: 800000','SDK finished offline-2: 800000') {
        Assert-ObserverCheck ([regex]::Matches($log,[regex]::Escape($line)).Count -eq 1) "Missing or repeated $line. $log"
    }

    # Exercise a real typed reference in the same project, then remove the direct
    # dependency. Summary depends on Settings itself, but cannot grant that reference.
    $asset = Join-Path $observer 'Plugin.cs'
    $binding = '        var settings = RizObservers.Settings;' +
        [Environment]::NewLine + '        RizEvents.Report($"Typed ShowScore={settings.ShowScore}");' + [Environment]::NewLine
    $load = '        var verbose ='
    [IO.File]::WriteAllText($asset,[IO.File]::ReadAllText($asset).Replace($load,$binding + $load))
    $typedManifest = $old.Replace('"riz.observer.sessions"','"riz.observer.sessions","riz.observer.settings"')
    [IO.File]::WriteAllText($manifest,$typedManifest)
    $null = Invoke-ObserverProject @('build',$observer,'--from',$BepDirectory) 'Be789.Signal.dll'
    foreach ($dependency in 'riz.observer.sessions','riz.observer.summary') {
        [IO.File]::WriteAllText($manifest,$old.Replace('riz.observer.sessions',$dependency))
        $failure = Invoke-ObserverProject @('build',$observer,'--from',$BepDirectory) 'Settings' -Reject
        Assert-ObserverCheck ($failure -match 'CS0117') "Expected the generated Settings property to be absent with only $dependency. $failure"
    }
    # A hand-written reference can still compile. Inspect the emitted DLL for undeclared dependencies.
    $projectFile = Join-Path $observer 'Signal.csproj'
    $projectText = [IO.File]::ReadAllText($projectFile)
    $typedSource = [IO.File]::ReadAllText($asset)
    try {
        [IO.File]::WriteAllText($manifest,$old)
        [IO.File]::WriteAllText($projectFile,$projectText.Replace('$(RizObserverSettings)', 'true'))
        [IO.File]::WriteAllText($asset,$typedSource.Replace('var settings = RizObservers.Settings;',
            'var settings = (global::RizToolbox.Be789.Settings)global::BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins["riz.observer.settings"].Instance;'))
        $null = Invoke-ObserverProject @('build',$observer,'--from',$BepDirectory) 'Undeclared be.789 observer reference' -Reject
    } finally {
        [IO.File]::WriteAllText($asset,$typedSource)
        [IO.File]::WriteAllText($projectFile,$projectText)
        [IO.File]::WriteAllText($manifest,$typedManifest)
    }
    $pack = Join-Path $root 'packages'
    $null = Invoke-ObserverProject @('pack',$observer,'--from',$BepDirectory,'--output',$pack) 'development archive'
    $archive = Join-Path $pack 'creator.signal-1.0.0-be789.zip'
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        Assert-ObserverCheck ($zip.Entries.Count -eq 2 -and $null -ne $zip.GetEntry('creator.signal/plugin.json') -and
            $null -ne $zip.GetEntry('creator.signal/Be789.Signal.dll')) 'Observer ZIP should only contain the mod DLL and its manifest.'
    } finally { $zip.Dispose() }
    Assert-ObserverCheck (!(Test-Path $env:RIZ_GAME)) 'The offline command touched RIZ_GAME.'
    Assert-ObserverCheck (@(Get-ChildItem -LiteralPath "$observer/obj/riz-be789" -Filter 'BepInEx.Core.dll' -Recurse).Count -eq 0) 'Temporary vendor copy left in the project.'
    $config = Join-Path $observer 'obj/riz-be789/config/creator.signal.cfg'
    $contents = [IO.File]::ReadAllText($config)
    Assert-ObserverCheck ($contents.Contains('ShowRunId = true')) 'Missing isolated BepInEx configuration.'
    [IO.File]::WriteAllText($config,$contents.Replace('ShowRunId = true','ShowRunId = false'))
    $changed = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory) 'Completed 2 synthetic runs.'
    Assert-ObserverCheck (!$changed.Contains('My observer started offline-') -and
        [regex]::Matches($changed,'My observer started\.').Count -eq 2) 'The next session did not read the edited config.'
    Assert-ObserverCheck ([regex]::Matches($changed,'Typed ShowScore=False').Count -eq 1) 'The authored observer did not read the loaded Settings instance.'
    $original = [IO.File]::ReadAllText($asset)
    $bad = $original.Replace('if (result.AssociatedWithObservedStart)', 'if (result.AssociatedWithObservedStart) throw new InvalidOperationException("test fault"); else')
    [IO.File]::WriteAllText($asset,$bad)
    $failed = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory) 'Observer callbacks failed (2)' -Reject
    Assert-ObserverCheck ($failed.Contains('Finished offline-2') -and !$failed.Contains('Completed 2 synthetic runs.')) 'Observer failure was not isolated.'
    Assert-ObserverCheck ([IO.File]::ReadAllText($config).Contains('ShowRunId = false')) 'Unsuccessful session overwrote config.'
    # Treat the received archive as self-contained. Rename it and keep the
    # source's edited settings in place to catch accidental project discovery.
    $received = Join-Path $pack 'received observer.zip'
    Copy-Item -LiteralPath $archive -Destination $received
    $zipHash = (Get-FileHash $received).Hash
    $inspect = @('doctor','--package',$received,'--from',$BepDirectory,'--json')
    $report = Invoke-ObserverProject $inspect '"checked"' | ConvertFrom-Json -AsHashtable
    Assert-ObserverCheck ($report.kind -ceq 'be789' -and $report.id -ceq 'creator.signal' -and
        $report.entryAssembly -ceq 'Be789.Signal.dll' -and $report.target -ceq 'steam-27110683' -and
        $report.archiveSha256 -eq $zipHash -and $report.files.Count -eq 2 -and
        !$report.requiresNativeConsent -and !$report.pluginCodeExecuted -and !$report.playerInstallable -and
        $report.dependencies.Count -eq 2 -and $report.dependencies -ccontains 'riz.observer.sessions' -and
        $report.dependencies -ccontains 'riz.observer.settings') 'Incorrect offline inspection of the received observer.'
    $zipDev = @('dev',$received,'--offline','--from',$BepDirectory)
    $null = Invoke-ObserverProject @('install',$received,'--game',$env:RIZ_GAME) 'Player installation' -Reject
    $null = Invoke-ObserverProject ($zipDev + @('--game',$env:RIZ_GAME)) 'Player installation' -Reject
    $null = Invoke-ObserverProject ($zipDev + @('--allow-native')) 'only for projects with declared' -Reject
    $null = Invoke-ObserverProject @('dev',$received,'--offline','--from',$wrong) 'be.789 版本' -Reject
    $testZip = Invoke-ObserverProject ($zipDev + @('--with',$sdk)) 'Completed 2 synthetic runs.'
    foreach ($line in 'Typed ShowScore=False','My observer started offline-1','SDK started offline-1','My observer finished offline-2: 800000','SDK finished offline-2: 800000') {
        Assert-ObserverCheck ([regex]::Matches($testZip,[regex]::Escape($line)).Count -eq 1) "Archive missed or repeated $line."
    }
    foreach ($transcript in $log,$changed,$testZip) {
        $timings = [regex]::Matches($transcript,'My observer timing [^\r\n]+')
        Assert-ObserverCheck ($timings.Count -eq 2 -and
            $timings[0].Value -ceq 'My observer timing offline-1: Fast 3, Late 1' -and
            $timings[1].Value -ceq 'My observer timing offline-2: unavailable') "Unexpected observer timing. $transcript"
    }
    Assert-ObserverCheck ((Get-FileHash $received).Hash -eq $zipHash -and [IO.File]::ReadAllText($config).Contains('ShowRunId = false') -and
        !$testZip.Contains('Observer settings:')) 'Archive test modified source settings or the ZIP.'

    foreach ($case in @(
        @{Name='id'; Change=$typedManifest.Replace('creator.signal','creator.other'); Error='ZIP root'},
        @{Name='version'; Change=$typedManifest.Replace('1.0.0','1.2.3'); Error='Cannot load observer'},
        @{Name='dependency'; Change=$typedManifest.Replace('riz.observer.settings','riz.observer.summary'); Error='Cannot load observer'},
        @{Name='policy'; Change=$typedManifest.Replace('isolated','normal'); Error='isolated scoring'},
        @{Name='extra'; Entry='creator.signal/undeclared.dll'; Error='only declared files'},
        @{Name='traversal'; Entry='creator.signal/../unexpected'; Error='不安全的文件名'},
        @{Name='duplicate'; Entry='creator.signal/PLUGIN.JSON'; Error='禁止链接'},
        @{Name='link'; Entry='creator.signal/linked.dll'; Error='禁止链接'}
    )) {
        $badZip = Join-Path $pack ($case.Name + '.zip')
        Copy-Item -LiteralPath $archive -Destination $badZip
        $copy = [IO.Compression.ZipFile]::Open($badZip,'Update')
        try {
            if ($case.ContainsKey('Change')) {
                $copy.GetEntry('creator.signal/plugin.json').Delete()
                $output = $copy.CreateEntry('creator.signal/plugin.json').Open()
                try { $output.Write([Text.Encoding]::UTF8.GetBytes($case.Change)) } finally { $output.Dispose() }
            } else {
                $added = $copy.CreateEntry($case.Entry)
                if ($case.Name -eq 'link') { $added.ExternalAttributes = [int][IO.FileAttributes]::ReparsePoint }
            }
        } finally { $copy.Dispose() }
        $deny = Invoke-ObserverProject @('doctor','--package',$badZip,'--from',$BepDirectory,'--json') '"rejected"' -Reject | ConvertFrom-Json -AsHashtable
        Assert-ObserverCheck ($deny.error.Contains($case.Error)) "Unexpected reason for $($case.Name): $($deny.error)"
    }
    $denied = Invoke-ObserverProject @('dev',(Join-Path $pack 'version.zip'),'--offline','--from',$BepDirectory) 'Cannot load observer' -Reject
    Assert-ObserverCheck (!$denied.Contains('Loaded be.789')) 'Started an observer with a mismatched version.'
    # A separate, explicitly opted-in native observer. Test real compiled
    # C++ arithmetic in the child, never in the CLI or a game installation.
    . "$PSScriptRoot/../Toolchain.Common.ps1"
    $bin = Join-Path (Get-RizMsvcDirectory -VcVarsPath (Get-RizVcVarsPath)) 'bin\Hostx64\x64'
    $native = Join-Path $root 'ScoreGoal'
    $definition = Join-Path $native 'plugin.json'
    $name = 'RizScore.dll'
    $dll = Join-Path $native "native/win-x64/$name"
    $nativeDev = @('dev',$native,'--offline','--from',$BepDirectory)
    $null = Invoke-ObserverProject @('new',$native,'--template','be789-native','--id','creator.goal') 'Build-Native.ps1'
    $null = Invoke-ObserverProject @('check',$native) 'Missing or linked' -Reject
    $null = Invoke-ObserverProject @('dev',$sdk,'--offline','--allow-native') 'Only offline be.789' -Reject
    $null = Invoke-ObserverProject @('dev',$observer,'--offline','--from',$BepDirectory,'--allow-native') 'only for projects with declared' -Reject
    & "$native/Build-Native.ps1" -CompilerDirectory $bin | Out-Host
    $digest = (Get-FileHash -LiteralPath $dll).Hash
    $json = [IO.File]::ReadAllText($definition)
    Assert-ObserverCheck ($json.Contains($digest)) 'Native template missed the built DLL digest.'
    $null = Invoke-ObserverProject @('check',$native,'--from',$BepDirectory) $digest
    $null = Invoke-ObserverProject $nativeDev 'use --allow-native' -Reject
    $null = Invoke-ObserverProject @('install',$native) 'Player installation' -Reject
    foreach ($case in @(
        @{Text=$json.Replace($digest,'0'*64); Reason='SHA-256 mismatch'},
        @{Text=$json.Replace($digest,'xyz'); Reason='SHA-256 digest'},
        @{Text=$json.Replace($name,'../RizScore.dll'); Reason='private DLL name'},
        @{Text=$json.Replace($name,'KERNEL32.dll'); Reason='private DLL name'},
        @{Text=$json.Replace($name,'NUL.dll'); Reason='private DLL name'},
        @{Text=$json.Replace('"sha256":','"file":"B.dll","sha256":'); Reason='file and sha256'}
    )) {
        [IO.File]::WriteAllText($definition,$case.Text)
        $null = Invoke-ObserverProject @('check',$native) $case.Reason -Reject
    }
    $meta = $json | ConvertFrom-Json
    $meta.nativeDependencies += @{file='rizscore.DLL'; sha256=$digest}
    [IO.File]::WriteAllText($definition,($meta | ConvertTo-Json -Depth 4))
    $null = Invoke-ObserverProject @('check',$native) 'private DLL name' -Reject
    $managed = Join-Path $native 'native/win-x64/Managed.dll'
    Copy-Item -LiteralPath $cli -Destination $managed
    [IO.File]::WriteAllText($definition,$json.Replace($name,'Managed.dll').Replace($digest,(Get-FileHash $managed).Hash))
    $null = Invoke-ObserverProject @('check',$native) 'native Windows x64' -Reject
    Assert-ObserverCheck (!(Test-Path "$native/obj/riz-be789")) 'Checking or refusing consent ran MSBuild.'
    $meta.nativeDependencies = @()
    [IO.File]::WriteAllText($definition,($meta | ConvertTo-Json -Depth 4))
    $null = Invoke-ObserverProject @('build',$native,'--from',$BepDirectory) 'Undeclared DllImport' -Reject
    [IO.File]::WriteAllText($definition,$json)
    $build = Invoke-ObserverProject @('build',$native,'--from',$BepDirectory) 'Be789.ScoreGoal.dll'
    $output = Split-Path -Parent (($build -split '\r?\n')[-1])
    Assert-ObserverCheck ((Get-FileHash "$output/native/win-x64/$name").Hash -eq $digest -and
        !(Test-Path "$output/native/win-x64/Managed.dll")) 'Build must stage only the declared library.'
    $run = Invoke-ObserverProject ($nativeDev + @('--with',$sdk,'--allow-native')) 'Completed 2 synthetic runs.'
    Assert-ObserverCheck ($run.Contains('Points to goal for offline-1: 350000') -and
        $run.Contains('Points to goal for offline-2: 0') -and $run.Contains('SDK finished offline-2: 800000') -and
        [regex]::Matches($run, 'Loading private DLL for creator.goal: RizScore.dll').Count -eq 1) 'Expected both real native results alongside the SDK.'
    $null = Invoke-ObserverProject $nativeDev 'use --allow-native' -Reject
    $goalConfig = Join-Path $native 'obj/riz-be789/config/creator.goal.cfg'
    $settings = [IO.File]::ReadAllText($goalConfig)
    [IO.File]::WriteAllText($goalConfig,$settings.Replace('Goal = 750000','Goal = 910000'))
    $solo = Invoke-ObserverProject ($nativeDev + @('--allow-native')) 'Completed 2 synthetic runs.'
    Assert-ObserverCheck ($solo.Contains('Points to goal for offline-1: 510000') -and
        $solo.Contains('Points to goal for offline-2: 110000') -and !$solo.Contains('Loaded SDK mod:')) 'Standalone native restart lost configuration.'
    $packLog = Invoke-ObserverProject @('pack',$native,'--from',$BepDirectory,'--output',$pack) 'development archive'
    Assert-ObserverCheck (!$packLog.Contains('Loading private DLL') -and !$build.Contains('Loading private DLL')) 'Executed a library outside dev.'
    $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $pack 'creator.goal-1.0.0-be789.zip'))
    try {
        Assert-ObserverCheck ($zip.Entries.Count -eq 3 -and $null -ne $zip.GetEntry('creator.goal/plugin.json') -and
            $null -ne $zip.GetEntry('creator.goal/Be789.ScoreGoal.dll')) 'Unexpected files in native development archive.'
        $stream = $zip.GetEntry("creator.goal/native/win-x64/$name").Open()
        try { Assert-ObserverCheck ((Get-FileHash -InputStream $stream).Hash -eq $digest) 'Wrong library was archived.' }
        finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    $sessionCopies = Get-ChildItem -LiteralPath "$native/obj/riz-be789" -Filter $name -Recurse -File
    $packedNative = Join-Path $pack 'creator.goal-1.0.0-be789.zip'
    $nativeJson = Invoke-ObserverProject @('doctor','--package',$packedNative,'--from',$BepDirectory,'--json') '"checked"' | ConvertFrom-Json -AsHashtable
    Assert-ObserverCheck ($nativeJson.requiresNativeConsent -and !$nativeJson.pluginCodeExecuted -and
        $nativeJson.files.Count -eq 3 -and ($nativeJson.files.sha256 -contains $digest)) 'Bad native archive report.'
    $nativeZipDev = @('dev',$packedNative,'--offline','--from',$BepDirectory)
    $denied = Invoke-ObserverProject $nativeZipDev 'use --allow-native' -Reject
    Assert-ObserverCheck (!$denied.Contains('Loading private DLL')) 'Loaded a private DLL without consent.'
    $approved = Invoke-ObserverProject ($nativeZipDev + @('--allow-native')) 'Completed 2 synthetic runs.'
    Assert-ObserverCheck ($approved.Contains('Points to goal for offline-1: 350000') -and
        $approved.Contains('Points to goal for offline-2: 0') -and
        [regex]::Matches($approved,'Loading private DLL for creator.goal: RizScore.dll').Count -eq 1 -and
        [IO.File]::ReadAllText($goalConfig).Contains('Goal = 910000')) 'Packaged native observer did not run with fresh settings.'
    $null = Invoke-ObserverProject $nativeZipDev 'use --allow-native' -Reject
    $substituted = Join-Path $pack 'substituted.zip'
    Copy-Item -LiteralPath $packedNative -Destination $substituted
    $copy = [IO.Compression.ZipFile]::Open($substituted,'Update')
    try {
        $library = $copy.GetEntry("creator.goal/native/win-x64/$name").Open()
        try { $library.WriteByte(0) } finally { $library.Dispose() }
    } finally { $copy.Dispose() }
    $null = Invoke-ObserverProject @('doctor','--package',$substituted,'--from',$BepDirectory) 'Native SHA-256 mismatch' -Reject
    $null = Invoke-ObserverProject @('dev',$substituted,'--offline','--from',$BepDirectory,'--allow-native') 'Native SHA-256 mismatch' -Reject
    Assert-ObserverCheck (@($sessionCopies | Where-Object { $_.FullName -match '[\\/]session[\\/]' }).Count -eq 0) 'Session DLL left after exit.'
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $KitDirectory 'tools/creator/RizToolbox.Installation.dll'))
    foreach ($id in 'creator.goal','creator.signal') {
        $rejected = $false
        try { $null = [RizToolbox.Installation.PlayerInstaller]::InspectArchive((Join-Path $pack "$id-1.0.0-be789.zip")) }
        catch {
            $reason = $_.Exception.GetBaseException()
            $rejected = $reason -is [IO.InvalidDataException] -and $reason.Message.Contains('be.789') -and $reason.Message.Contains('riz dev')
        }
        Assert-ObserverCheck $rejected "Player did not recognize the development archive for $id."
    }
    Assert-ObserverCheck (!(Test-Path $env:RIZ_GAME)) 'Native author tests must stay outside the game.'
    & "$PSScriptRoot/Test-CreatorReplay.ps1" -KitDirectory $KitDirectory -BepDirectory $BepDirectory -ObserverPackage $received -CompanionProject $sdk -OutputDirectory (Join-Path $root 'replay')
    Write-Output "PASS Creator be.789 ($script:checks checks), real loader, C++ x64, 3 bundled observers + 1 authored observer + SDK companion, 2 synthetic runs"
} finally { $env:RIZ_GAME = $prior }
