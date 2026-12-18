> 0.4.0 / SDK 1.8.0 的当前状态见[开发清单](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/docs/ROADMAP-0.4.md)。本文适用于单独构建的 V5 引擎候选包。日常查分、快捷键和界面模组可直接使用普通 Runtime 或 Basic 包。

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

3. 确认两个插件的 `Succeeded` 都是 `True`。如果第一个插件未能启用，命令会停下，先查看返回的 `Message`。到选曲页，在 **LOCAL Catalog** 中选择 **Tide Signal** 和 **Easy**，点击 **Request play**。新版曲库会先显示 **Preparing...** 和曲名。首次开局检查可能耗时十几秒。若显示 **Browse only**，请核对安装版本、启动选项和插件状态。
4. 添加曲目时，在 `BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/` 下复制 `tide-signal`，为新文件夹取一个独立的英文或数字 ID，再替换其中的谱面、音频、曲绘和 `song.json`。重新进入选曲页刷新。格式说明见[作者包文档](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/templates/author-kit/README.md)。

本地谱游玩中，点暂停菜单的「返回」可以直接退出到选曲页。正常打完后，**LOCAL RESULT** 窗口单独显示本局成绩。点击 **Retry** 重新游玩当前谱面，点击 **Return** 回到选曲页。重试和返回需要等场景切换完成。试玩前建议保留原存档备份。需要恢复纯浏览时移除本地开局的启动参数并重启游戏。

收到单曲 ZIP 后，先退出游戏。在同版本作者包根目录用 `./New-RizSong.ps1 ./my-song.zip` 检查，确认曲名、作者和难度后，加 `-GameDirectory $game` 安装。同名默认停止，加 `-KeepBoth` 会给新曲目的 ID 追加编号。此命令只处理单曲，不能用来安装模组。下次进入主菜单或选曲页时，曲库会自动检查新增曲目。

在同版本作者包的根目录运行 `./Get-RizRunReport.ps1 -GameDirectory $game -Local`，可列出本次启动以来已经显示的本地结算。重试后的结算会另占一行。需要保留从启动开始的 Info 日志。

## 卸载

退出游戏，在解压目录运行以下命令。卸载器根据安装记录移除内容仍匹配的文件，保留用户改动、生成的数据和重装所需的归属标记。

```powershell
./scripts/Uninstall.ps1 -GameDirectory $game
```
