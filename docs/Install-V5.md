> 0.4.0 / SDK 1.8.0 的当前状态见[开发清单](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/docs/ROADMAP-0.4.md)。本文适用于单独构建的 V5 引擎候选包。日常安装与更新请使用 [Player](Player.md)。

# RizToolbox 候选包安装

适用于 Windows 64 位 Steam 版 Rizline，每个包只支持一个游戏构建。旧包对应 25977441，新 LOCAL 测试包对应 27110683。两个包的原版方法位置和验证记录不能混用。解压整个 ZIP 到游戏目录之外的文件夹，在该文件夹打开 PowerShell 7.2 或更高版本。

## 一次安装自制谱曲库

带有 `local-library.json` 的 Steam 27110683 LOCAL 包可以一次装好框架、曲库、浏览器和示例曲《Tide Signal》。退出游戏，把整个 LOCAL ZIP 解压到游戏目录外。在解压目录打开 PowerShell，把下方路径换成 Steam「浏览本地文件」打开的目录。Python 和 `pefile` 的检查方法见下文「首次安装或升级」。

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Rizline'
./scripts/Install-EngineTransportCandidate.ps1 -GameDirectory $game -WithLocalLibrary
```

- 先检查包时，在命令末尾加 `-ValidateOnly`。检查通过时，`localLibraryFiles` 应为 8，`preservedLibraryFiles` 表示其中有几个文件已手动安装并将保留。正式安装时去掉 `-ValidateOnly`。
- 在 Steam 启动选项中添加 `--riztoolbox-local-play`。接下来按「试玩自制谱」启用模组，在选曲页开局。
- 升级曲库时再次加上 `-WithLocalLibrary`。省略它只安装或更新框架，保留已有曲库。安装器沿用当前模组启用设置。
- 内容相同的手动安装文件会留在原处，卸载时也会保留。遇到内容不同的同名文件或修改过的示例，安装器会停止并显示路径。请先备份改动。自己的曲目应放在独立的文件夹中。

## 选择版本

标准玩家包有纯底层版和带基础模组的版本。解压后，可在 PowerShell 中查看这个包实际选择的模组：

```powershell
(Get-Content -Raw './candidate/evidence/base-package-manifest.json' | ConvertFrom-Json).basicPlugins
```

`basic.song-scores` 提供歌曲和最好成绩面板，`basic.theme` 调整主题颜色，`basic.quick-panel` 用 F8 开关面板并播放自备 WAV。纯底层版的选择为空。带模组的 ZIP 内附 `docs/Basic-plugins.md` 和所选模组的配置样例。

## 查询游戏构建

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Rizline'
./scripts/Install-EngineTransportCandidate.ps1 -GameDirectory $game -CheckCompatibility
```

把路径换成 Steam「浏览本地文件」打开的目录。命令读取本地游戏指纹和依赖清单，并输出 JSON。看到 `advancedRuntime.eligibleByBuild: true` 后，可以继续用 `-ValidateOnly` 检查 V5 候选包。这个标记仅说明存在对应构建的适配。必须再核对候选包内的实际目标、游戏文件和整套验证记录。

27110683 普通包支持本地曲库浏览。需要测试本地开局时，先在隔离目录验证同版本的 V5 包，按需添加启动参数 `--riztoolbox-local-play`，并通过 SDK 的 `CheckPlaySupport()` 查询可用状态。保护入口未就绪时应停止开局。请勿把两种包的文件叠加复制。

游戏运行时可加 `-IncludeRunningHost`。例如，`-CheckCompatibility -IncludeRunningHost` 会同时显示当前进程的宿主状态。只有当启动记录属于该目录下的游戏进程，且记录时间晚于或等于进程启动时间，结果才显示 `current-report`。看到 `no-current-report` 表示本次启动还没有可核实的宿主记录。

## 首次安装或升级

1. 退出 Rizline。在 Steam 库中右键点击 Rizline，选择「管理 → 浏览本地文件」，复制打开的目录路径。
2. 安装器使用 Python 3.10 或更高版本和 `pefile` 核对游戏文件。下面的命令检查当前解释器。如果提示缺少 `pefile`，运行 `python -m pip install pefile==2024.8.26`。

   ```powershell
   python -c "import sys, pefile; print(sys.version, pefile.__version__)"
   ```

3. 把下方游戏路径换成刚复制的路径。先运行检查。看到 `"passed":true` 后，执行第二条安装命令。

   ```powershell
   $game = 'D:\SteamLibrary\steamapps\common\Rizline'
   ./scripts/Install-EngineTransportCandidate.ps1 -GameDirectory $game -CandidateDirectory ./candidate -ValidateOnly
   ./scripts/Install-EngineTransportCandidate.ps1 -GameDirectory $game -CandidateDirectory ./candidate
   ```

   如果使用专用 Python 环境，在两条命令末尾都加上 `-Python '解释器的完整路径'`。压缩包已包含安装所需的 BepInEx 运行库。

4. 从 Steam 正常启动游戏。进入主菜单后，在同一窗口运行以下命令，查看宿主已完成的更新次数和发现的插件。

   ```powershell
   $status = Get-Content -Raw -LiteralPath "$game/BepInEx/RizToolbox/status.json" | ConvertFrom-Json
   $status.lastCompletedHostTickSequence
   $status.plugins | Select-Object Id, State, DesiredEnabled
   ```

已有安装会保留启用意愿。升级后若快捷面板处于停用状态，可以在游戏运行时执行以下命令启用它。

```powershell
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId basic.quick-panel
```

## 试玩自制谱

1. 已经用 `-WithLocalLibrary` 安装的玩家可直接进行第 2 步。若只装了 Steam 27110683 LOCAL 框架，还可以在退出游戏后手动把同版 `RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip` 解压到游戏根目录。两种方式任选其一，请勿覆盖自己的文件。
2. 打开 Steam 游戏属性，在启动选项中添加 `--riztoolbox-local-play`。启动游戏，进入主菜单。在本安装包的解压目录中运行以下命令。

   ```powershell
   ./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'sample.local-library,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
   ```

3. 确认两个插件的 `Succeeded` 都是 `True`。如果第一个插件未能启用，命令会停下，先查看返回的 `Message`。在主菜单点 **开始**，在选曲页顶部曲包栏点 **本地谱**。选中 **Tide Signal** 和 **Easy** 后，点曲卡上的 **PLAY**。首次开局可能要等十几秒。如果只有曲卡、没有 **PLAY**，请核对游戏版本、安装包、启动选项和谱面资源。点顶部 **返回** 可切回原版曲库。
4. 添加曲目时，在 `BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/` 下复制 `tide-signal`，为新文件夹取一个独立的英文或数字 ID，再替换其中的谱面、音频、曲绘和 `song.json`。重新进入选曲页刷新。格式说明见[作者包文档](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/templates/author-kit/README.md)。

游玩时可以从暂停菜单直接重试或返回选曲。正常打完后，游戏的确认窗口单独显示本局成绩。选 **确认** 可重试同一张谱，选 **取消** 可返回选曲页。切换场景时请等待。试玩前建议保留原存档备份。需要恢复纯浏览时移除本地开局的启动参数并重启游戏。

收到单曲 ZIP 后，先退出游戏。在同版本作者包根目录用 `./New-RizSong.ps1 ./my-song.zip` 检查，确认曲名、作者和难度后，加 `-GameDirectory $game` 安装。同名默认停止，加 `-KeepBoth` 会给新曲目的 ID 追加编号。此命令只处理单曲，不能用来安装模组。下次进入主菜单或选曲页时，曲库会自动检查新增曲目。

在同版本作者包的根目录运行 `./Get-RizRunReport.ps1 -GameDirectory $game -Local`，可列出本次启动以来已经显示的本地结算。重试后的结算会另占一行。需要保留从启动开始的 Info 日志。

## 卸载

退出游戏，在解压目录运行以下命令。卸载器根据安装记录移除内容仍匹配的文件，保留用户改动、生成的数据和重装所需的归属标记。

```powershell
./scripts/Uninstall.ps1 -GameDirectory $game
```

## 打包本地游玩版 Player

仅供维护者。玩家请使用 [Player](Player.md)。不要向其他人分发游戏目录、引擎验证所用的原版文件或本地验证记录。

在仓库根目录打开 PowerShell 7，直接执行以下脚本。跨进程使用 `pwsh -File` 传递多个包名会丢失数组边界。构建脚本会拒绝多出的位置参数。

```powershell
$out = Join-Path $env:TEMP ("riz-pair-" + [guid]::NewGuid().ToString('N'))
./scripts/Build.ps1 -SkipTests -Steam27110683Profile -PackageKind Basic,Author -DistributionOutputDirectory "$out/dist"
$creator = ./scripts/New-AuthorKit.ps1 -DistributionDirectory "$out/dist/author" -OutputDirectory "$out/creator"
./scripts/Test-AuthorKit.ps1 -ArchivePath $creator.ArchivePath -OutputDirectory "$out/external"
$basic = "$out/dist/basic"
$kit = $creator.Kit
$samples = "$out/external/sample-packages"
```

Creator 在 `sdk/player-build.json` 记录普通运行时、SDK 引用、作者工具和示例源码的 SHA-256。外部示例编译完后，`sample-packages/player-samples.json` 关联这份记录与生成的模组 ZIP。保留整个目录。打包器会在写入前检查两份记录。文件不匹配时应重新构建相应输出。这里只检查批次和文件一致性，完整回归由 Actions 和发布验收另行执行。

用 `scripts/Build-SteamLocalPreview.ps1` 生成同版本的 candidate 目录。私有证据必须同时通过原生传输、托管程序集、引擎、操作入口及成绩隔离所需的现有检查。仅有普通构建无法生成 LOCAL 版。下面的 `$offline` 为供校验的游戏副本，`$candidate` 为通过验证的 candidate 目录。

```powershell
$common = @{
    DistributionDirectory = $basic
    CreatorDirectory = $kit
    SampleDirectory = $samples
}
./scripts/diagnostics/Test-PlayerCreatorBuild.ps1 @common -OutputDirectory "$out/pair-checks"
$regular = ./scripts/New-Player.ps1 @common -OutputDirectory "$out/regular" -BundleOnly
$local = ./scripts/New-Player.ps1 @common -OutputDirectory "$out/local" `
    -LocalCandidateDirectory $candidate -OfflineGameDirectory $offline
if ($local.Variant -cne 'LOCAL') { throw 'Expected a LOCAL Player' }
& $local.Executable --verify
if ($LASTEXITCODE) { throw 'Player self-check failed' }
```

该流程复核同版 GameAssembly、UnityPlayer 和游戏主程序，并校验构建快照、公开 SDK 与候选包中的每一项。LOCAL 启动组件原样装入 Player。安装器读取现有的启动声明，运行时仍按版本、启动许可和实际模块需求判断是否唤醒成绩保护。任一条件缺失都不能由清单或模组单独授予游玩权限。常规构建不包含该声明。

`tests/RizToolbox.Installation.Tests` 可将 `$regular.BundlePath` 作为第七个参数，前六项依次为 LOCAL 的 player.zip、同版离线 GameAssembly.dll 的路径、独立测试模组 ZIP、单曲 ZIP、be.789 目录及 Creator 的 riz.dll。此模式只在测试目录复制文件并核对安装事务，不会启动游戏。

在独立游戏副本中验证本地游玩时，使用 `Test-LocalCatalog.ps1 -RunSong -IsolatedDesktop -UsePlayerLocalOptIn`。此选项要求安装记录持有对应的 `local-play.json`，并省略 `--riztoolbox-local-play`。诊断程序仍会传入测试局次和日志参数。Creator 的 `riz doctor --game` 可在启动前只读检查当前安装与观察插件的归属。

要核对练习工具，先在独立副本安装同批次的本地游玩版，导入示例曲包 Tide Signal。关闭游戏并保持 Steam 运行。以下命令使用已解压的 Creator、安装器内对应的 Player ZIP 和两个全新的输出目录。

```powershell
./scripts/diagnostics/Test-LocalCatalog.ps1 -IsolatedGameDirectory $game -KitDirectory $kit `
    -StandardPlayerZip $playerZip -IsolatedDesktop -RunSong -ResultAction RetryAndReturn `
    -TestPracticePause -Out $out -RestoreDirectory $restore
```

测试时让第一枚音符自然漏击。练习工具请求原版暂停，独立 SDK 模组核对暂停的发起者，随后请求继续。两局各自记录游玩、暂停、继续三次显示回调。用 `practice.log` 对照 `catalog.json` 的局次和暂停版本，再检查重试、返回选曲、原版成绩摘要及退出状态。原版控件挂载失败会使测试失败。控件位置、遮挡和手柄操作还需目视检查。
