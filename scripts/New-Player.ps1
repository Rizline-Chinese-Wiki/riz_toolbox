#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DistributionDirectory,
    [Parameter(Mandatory)][string]$CreatorDirectory,
    [Parameter(Mandatory)][string]$SampleDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$LocalCandidateDirectory,
    [string]$OfflineGameDirectory,
    [switch]$BundleOnly
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'PackageDistribution.Common.ps1')
$repo = Split-Path -Parent $PSScriptRoot
$src = (Resolve-Path -LiteralPath $DistributionDirectory).Path
$kit = (Resolve-Path -LiteralPath $CreatorDirectory).Path
$samples = (Resolve-Path -LiteralPath $SampleDirectory).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
foreach ($dir in @($src,$kit,$samples,$output)) { Assert-DistributionPathWithoutLinks $dir }
if (Test-Path -LiteralPath $output) { throw 'Choose a new Player output directory.' }
$package = Join-Path $src 'package'
$identity = Get-Content -LiteralPath "$src/package-manifest.json" -Raw | ConvertFrom-Json
$null = Assert-RuntimeDistribution $package $identity Runtime
if ($identity.version -cne '0.4.0' -or $identity.targetSteamBuildId -ne 27110683 -or
    'basic.theme' -cnotin $identity.basicPlugins) { throw 'Expected the 27110683 Basic distribution.' }
$runtime = 'BepInEx/plugins/RizToolbox'
$profile = Get-Content "$package/$runtime/profiles/steam-27110683.json" -Raw | ConvertFrom-Json
if ((Get-DistributionHash "$kit/tools/creator/RizToolbox.Sdk.dll") -cne
    (Get-DistributionHash "$package/$runtime/RizToolbox.Sdk.dll")) { throw 'Creator and Player must use the same SDK.' }
$loader = Join-Path $repo '.tools/bepinex-789.zip'
$lock = Get-Content "$repo/dependencies.lock.json" -Raw | ConvertFrom-Json
if ((Get-DistributionHash $loader) -cne $lock.bepinex.sha256) { throw 'BepInEx source archive mismatch.' }

$variant = 'Runtime'
$localCandidate = $null
if ($PSBoundParameters.ContainsKey('LocalCandidateDirectory') -or $PSBoundParameters.ContainsKey('OfflineGameDirectory')) {
    if (!$LocalCandidateDirectory -or !$OfflineGameDirectory) {
        throw 'Supply both a verified LOCAL candidate and the offline game image directory.'
    }
    . (Join-Path $PSScriptRoot 'PlayerLocal.Common.ps1')
    $localCandidate = Get-PlayerLocalCandidate $repo $LocalCandidateDirectory $OfflineGameDirectory $package
    $variant = 'LOCAL'
}
$null = New-Item -ItemType Directory -Path $output
$bundle = Join-Path $output 'player.zip'
$index = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
$mods = [Collections.Generic.List[object]]::new()
$fixed = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
$utf8 = [Text.UTF8Encoding]::new($false)
function Get-PlayerDigest([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}
function Read-PlayerEntry([IO.Compression.ZipArchiveEntry]$Entry) {
    if (!$Entry -or ($Entry.Length -le 0 -or $Entry.Length -gt 64MB)) {
        throw 'Missing or oversized Player component.'
    }
    $inputStream = $Entry.Open()
    $buffer = [IO.MemoryStream]::new()
    try {
        $inputStream.CopyTo($buffer)
        if ($buffer.Length -ne $Entry.Length) { throw 'Incomplete component.' }
        return ,$buffer.ToArray()
    } finally { $buffer.Dispose(); $inputStream.Dispose() }
}
function Write-PlayerEntry([string]$Name,[byte[]]$Bytes) {
    $entry = $zip.CreateEntry($Name,[IO.Compression.CompressionLevel]::Optimal)
    $entry.LastWriteTime = $fixed
    $s = $entry.Open()
    try { $s.Write($Bytes,0,$Bytes.Length) } finally { $s.Dispose() }
}
function Add-PlayerFile([string]$Relative,[byte[]]$Bytes) {
    if ($Relative -cnotmatch '^[a-zA-Z0-9_.+/-]+$' -or $Relative -match '(^|/)\.{0,2}(/|$)') { throw "Invalid file $Relative" }
    $index.Add($Relative,(Get-PlayerDigest $Bytes))
    Write-PlayerEntry "data/$Relative" $Bytes
}
function Add-PlayerMod([string]$Id,[string]$Title,[string]$Description,[bool]$Enabled) {
    $modRoot = "BepInEx/RizToolbox/mods/$Id"
    if ($Id -ceq 'tools.local-catalog') {
        $folder = "$kit/tools/$Id"
        $m = Get-Content "$folder/plugin.json" -Raw | ConvertFrom-Json
        if ($m.id -cne $Id -or $m.entryAssembly -cne 'RizToolbox.Examples.dll' -or
            $m.entryType -cne 'RizToolbox.Examples.LocalCatalogBrowserPlugin') { throw 'Unexpected stock song browser.' }
        foreach ($name in @('plugin.json',$m.entryAssembly)) {
            Add-PlayerFile "$modRoot/$name" ([IO.File]::ReadAllBytes("$folder/$name"))
        }
    } elseif (!$index.ContainsKey("$modRoot/plugin.json")) {
        $files = @(Get-ChildItem -LiteralPath $samples -Filter "$Id-*.zip" -File)
        if ($files.Count -ne 1) {
            throw "Missing, ambiguous or changed Creator mod $Id"
        }
        $z = [IO.Compression.ZipFile]::OpenRead($files[0].FullName)
        try {
            $manifest = Read-PlayerEntry $z.GetEntry("$Id/plugin.json")
            $m = $utf8.GetString($manifest).TrimStart([char]0xfeff) | ConvertFrom-Json
            if ($z.Entries.Count -ne 2 -or $m.id -cne $Id -or $m.entryAssembly -cnotmatch '^[A-Za-z0-9_.-]+\.dll$') {
                throw "Unexpected Creator mod layout $Id"
            }
            Add-PlayerFile "$modRoot/plugin.json" $manifest
            $assembly = Read-PlayerEntry $z.GetEntry("$Id/$($m.entryAssembly)")
            if ($files[0].BaseName -cne "$Id-$((Get-PlayerDigest $assembly).Substring(0,10))") { throw "Creator DLL changed: $Id" }
            Add-PlayerFile "$modRoot/$($m.entryAssembly)" $assembly
        } finally { $z.Dispose() }
    }
    $mods.Add([ordered]@{ id=$Id; title=$Title; description=$Description; enabled=$Enabled })
}

$zip = [IO.Compression.ZipFile]::Open($bundle,[IO.Compression.ZipArchiveMode]::Create)
try {
    if ($localCandidate) {
        # Keep all runtime and license files from the verified graph together.
        # Only independent managed mods come from the ordinary distribution.
        foreach ($file in $localCandidate.Manifest.files | Sort-Object path) {
            $bytes = [IO.File]::ReadAllBytes((Get-EnginePackageFile $localCandidate.PackageRoot $file.path))
            if ((Get-PlayerDigest $bytes) -cne $file.sha256) { throw "LOCAL file changed: $($file.path)" }
            Add-PlayerFile $file.path $bytes
        }
        Add-PlayerFile 'BepInEx/RizToolbox/local-play.json' $utf8.GetBytes('{"schemaVersion":1,"targetSteamBuildId":27110683,"localPlay":true}')
    }
    foreach ($file in $identity.files | Sort-Object path) {
        if ($localCandidate -and !$file.path.StartsWith('BepInEx/RizToolbox/mods/basic.theme/')) { continue }
        if ($file.path.StartsWith('BepInEx/RizToolbox/mods/') -and !$file.path.StartsWith('BepInEx/RizToolbox/mods/basic.theme/')) { continue }
        Add-PlayerFile $file.path ([IO.File]::ReadAllBytes("$package/$($file.path)"))
    }
    $bep = [IO.Compression.ZipFile]::OpenRead($loader)
    try {
        $chainHash = Get-PlayerDigest (Read-PlayerEntry $bep.GetEntry('BepInEx/core/BepInEx.Unity.IL2CPP.dll'))
        foreach ($entry in $bep.Entries | Sort-Object FullName) {
            if ($entry.Name -and ($entry.FullName.StartsWith('dotnet/') -or $entry.FullName -ceq 'BepInEx/core/dobby.dll')) {
                Add-PlayerFile $entry.FullName (Read-PlayerEntry $entry)
            }
        }
        $ini = $utf8.GetString((Read-PlayerEntry $bep.GetEntry('doorstop_config.ini')))
        $ini = $ini -replace '(?m)^target_assembly\s*=.*$', 'target_assembly = BepInEx\plugins\RizToolbox\RizToolbox.Loader.dll'
        if (!$ini.Contains('target_assembly = BepInEx\plugins\RizToolbox\RizToolbox.Loader.dll')) { throw 'Doorstop entry mismatch.' }
        Add-PlayerFile 'doorstop_config.ini' $utf8.GetBytes($ini)
    } finally { $bep.Dispose() }

    Add-PlayerFile 'BepInEx/RizToolbox/settings.json' $utf8.GetBytes('{"enableExamples":false,"runSelfValidation":false}')
    Add-PlayerFile 'BepInEx/RizToolbox/runtime.json' $utf8.GetBytes('{"schemaVersion":1,"mode":"Standard","logLevel":"Info","fullAuditEachTick":false,"enableProofPlugins":false}')
    Add-PlayerMod 'riz.mod-manager' '模组管理' '选曲页打开设置，点「模组」查看依赖、启停和诊断。' $true
    Add-PlayerMod 'sample.local-library' '本地曲库' '识别导入的自制谱，整理曲目和难度。' $true
    $catalogText = if ($localCandidate) { '在选曲页的「本地谱」中选曲。成绩隔离就绪后可独立游玩，无需启动参数。' }
        else { '在选曲页显示曲卡。此预览版仅浏览，暂不支持开局。' }
    Add-PlayerMod 'tools.local-catalog' '本地谱入口' $catalogText $true
    Add-PlayerMod 'sample.play-keys' '游玩快捷键' '按 F6 暂停或继续，按 F7 重试。' $true
    Add-PlayerMod 'riz.song-scores' '成绩工具' '选曲页点「查分」，查看当前曲目各难度的最佳成绩。' $true
    Add-PlayerMod 'riz.background-play' '后台播放' '切换到其他窗口时让游戏继续运行。' $false
    Add-PlayerMod 'sample.judgement-analysis' '判定分析' '在结算页显示 Fast 和 Late 次数。' $false
    $practiceText = if ($localCandidate) { '本地谱 Miss 后打开原版暂停菜单。可在模组设置中调整触发条件。' }
        else { '需要本地游玩版。不会暂停官方曲目。' }
    Add-PlayerMod 'riz.practice-tools' '练习工具' $practiceText $false
    Add-PlayerMod 'basic.theme' '自定义主题' '从主题 ZIP 应用颜色、PNG 和内置字体，可随时停用恢复。' $false
    $manifest = [ordered]@{
        schemaVersion=1; version=$identity.version; targetSteamBuildId=27110683; sdkVersion='1.8.0'
        gameAssemblySha256=$profile.gameAssemblySha256; bepInExSha256=$chainHash; variant=$variant
        mods=$mods.ToArray()
        files=@(foreach ($pair in $index.GetEnumerator()) { [ordered]@{ path=$pair.Key; sha256=$pair.Value } })
    }
    Write-PlayerEntry 'player.json' $utf8.GetBytes(($manifest | ConvertTo-Json -Depth 6 -Compress))
} finally { $zip.Dispose() }
$exe = $null
if (!$BundleOnly) {
    $project = Join-Path $repo 'tools/RizToolbox.Player/RizToolbox.Player.csproj'
    & dotnet publish $project -c Release -r win-x64 "-p:PlayerBundlePath=$bundle" -o "$output/app" -m:1 --nologo | Out-Host
    if ($LASTEXITCODE) { throw 'Player publish failed.' }
    $exe = Join-Path $output 'app/RizToolbox.exe'
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Missing single-file Player.' }
}
[pscustomobject]@{
    Variant=$variant
    BundlePath=$bundle
    Executable=$exe
    Files=$index.Count
    Mods=$mods.Count
    BundleSha256=(Get-DistributionHash $bundle)
    ExecutableSha256=if ($exe) { Get-DistributionHash $exe } else { $null }
}
