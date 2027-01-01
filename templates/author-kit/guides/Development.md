# 开发命令

[返回 Creator](../README.md)　·　请在解压后的 Creator 根目录运行命令。

[用 riz 创建、验证和部署](#用-riz-创建验证和部署)　·　[核对已安装的 Player](#核对已安装的-player)　·　[预览两次结算](#预览两次结算)　·　[一起预览两个模组](#一起预览两个模组)　·　[离线预览模组设置](#离线预览模组设置)　·　[保存代码时自动编译](#保存代码时自动编译)　·　[开发中替换托管代码](#开发中替换托管代码)　·　[使用 dotnet 模板手动创建项目](#使用-dotnet-模板手动创建项目)

## 用 riz 创建、验证和部署

在 PowerShell 7.2 或更高版本中执行下列命令。已从[首页](../README.md)创建 `TimingDemo` 的作者可跳过 `new`。首次还原 .NET 6 目标包时可能需要联网。

```powershell
.\riz.cmd doctor
.\riz.cmd new TimingDemo --template timing --id wiki.timing
.\riz.cmd check TimingDemo
.\riz.cmd build TimingDemo
.\riz.cmd pack TimingDemo --output .\packages
```

- `new` 省略 `--template` 会提供选择。除了 `timing`，还有监听原版场景的 `mod`、无需 C# 的 `song`、`theme` 和用代码注册内容的 `provider`。目标目录必须为空。`timing`、`hud`、`mod` 默认支持热重载。请用作者自己的 ID，例如 `studio.timing`，避开保留前缀 `basic.`、`example.`、`probe.`、`tools.`。
- `check` 检查清单、SDK 范围、项目名和能力声明。给出 `--game` 后还检查已安装的依赖和版本冲突。可选能力缺失会提示。实际场景能否使用由运行时决定。
- `build` 编译并检查产物的托管引用及入口类。模板里的 `Plugin` 应为公开的非抽象类，且有公开无参构造函数。对曲目和主题文件夹执行素材检查。只对可信项目执行编译和打包。
- `pack` 生成玩家可导入的 ZIP。未指定输出目录时模组保存在工程的 `bin/packages`，曲包和主题包保存在项目文件夹的上一级。
- `doctor` 检查开发环境，指定游戏目录后核对游戏指纹、SDK 和最近一份宿主快照。
- `.\riz.cmd doctor --bepinex "D:\SteamLibrary\steamapps\common\Rizline\BepInEx"` 可在安装 Player 之前单独执行。它忽略 `RIZ_GAME`，向标准输出写入与安装器相同的 JSON 插件报告。可重定向到文件。命令成功表示检查已完成，具体问题见 `Items[].Issues`。

旧插件检查使用本机 BepInEx 6.0.0-be.789 的已核对组件，只识别直接继承 IL2CPP `BasePlugin` 的顶层入口。`GameReferences` 按程序集列出 Unity、Il2Cpp 和 Assembly-CSharp 引用。未识别的 DLL 可能是辅助库。检查不加载插件，不验证实际运行兼容性。

### 交付前检查包

用刚才打出的 ZIP 试一下。换成其他作者的模组、单曲或主题 ZIP 也可以。命令复用 Player 导入前的离线检查，忽略 `RIZ_GAME`，无需启动游戏。

```powershell
$zip = Get-ChildItem .\packages\wiki.timing-*.zip | Sort-Object LastWriteTime -Descending | Select-Object -First 1
.\riz.cmd doctor --package $zip.FullName
.\riz.cmd doctor --package $zip.FullName --json > package-report.json
```

每份 ZIP 报告都包含类型、ID 和 SHA-256。模组还会列出入口声明、SDK 范围、能力提示、依赖声明和包内文件指纹。也可传入解压后的模组子目录，例如 `--package .\unpacked\wiki.timing`。目录名称必须与 `plugin.json` 的 ID 相同。

退出码 0 和 `status=checked` 表示通过离线检查。退出码 1 和 `status=rejected` 表示包被拒绝，原因见 `error`。命令不执行模组代码，无法证明代码安全或运行正常。Player 导入时还会按实际安装情况检查依赖和冲突。

### 部署到游戏

先关闭游戏。对 C# 模组执行 `riz install` 会编译并直接安装到同版 Player，不会生成 ZIP，也不会覆盖已有模组。需要分发时再执行 `riz pack`。玩家拿到 ZIP 后只需用 Player 导入。

```powershell
$env:RIZ_GAME = 'D:\SteamLibrary\steamapps\common\Rizline'
.\riz.cmd doctor
.\riz.cmd install TimingDemo
.\riz.cmd new my-song --template song
.\riz.cmd pack my-song
.\riz.cmd install my-song --keep-both
```

`install` 和 `dev` 可以改用 `--game <游戏目录>`。自制谱导入需要本地曲库插件。编辑 `my-song/song.json` 和素材后再次检查，验证通过才交给玩家。已有的 `New-RizMod.ps1` 和 `New-RizSong.ps1` 仍可单独用于脚本。

其他示例也在 `samples`。LiveInfo 读取游戏显示值，JudgementAnalysis 排除无效偏差，HookMonitor 关联原版调用前后，PlayKeys 注册 F6 暂停或继续、F7 重试。启用前确认按键没有被其他模组占用。

Player 的「成绩工具」直接使用 `SongScores` 项目生成的独立 ZIP。想写同类模组，在 `plugin.json` 声明 `riz.scenes`、`riz.ui.windows` 和 `riz.navigation.official-chart-selection`，再在 `OnEnable` 中注册一个选曲页按钮。

```csharp
var tab = ctx.Menu.AddSongSelectButton("records", "成绩", () =>
{
    var read = ctx.Selection.ReadSongScores();
    if (!read.Success || read.Value is not { } song) return;
    var selected = song.Charts.Single(row => row.Chart.Id == song.Selection.ChartId);
    var message = selected.Best?.Score.ToString() ?? "暂无记录";
    ctx.Menu.ShowMessage(new("records-detail", "当前难度最佳成绩", message));
});
if (!tab.Success) ctx.Log.Log(LogLevel.Warning, tab.Error!.Message);
```

注册成功后，框架会等原版曲卡就绪再显示按钮。离开场景时撤下按钮，下次进入自动重建。停用模组后释放注册。`Best` 为空代表没有原版记录，请保留已记录的零分。此操作不会开局或写入成绩。

## 核对已安装的 Player

在 Creator 目录运行 `.\riz.cmd doctor --game "D:\SteamLibrary\steamapps\common\Rizline"`，路径换成自己的游戏目录。命令只读取安装记录和文件，显示 Player 类型、清单指纹和 be.789 观察插件的安装状态。它不会启动游戏、修复文件或改写插件收据。

普通 Player 会与 `sdk/player-build.json` 中的运行时逐项比对。LOCAL 版使用单独验证的引擎，按自己的安装记录检查文件，并与 Creator 比对 SDK 和游戏配置。文件缺失或被修改时先用原版型安装器修复。遇到构建不一致时，请下载同一批次的 Player 和 Creator。已安装的观察插件仍需在游戏中确认回调。

若有 `BepInEx/RizToolbox/runtime-startup.json`，`doctor --game` 还会显示最近一次启动记录的进程 ID 和记录时间（UTC）。这条记录可能来自更新前的版本。进程启动到托管入口的耗时由系统时间估算。托管入口到宿主首回调、宿主初始化、首个 Tick 分别使用单调计时。传输附着也从托管入口计时，可能早于或晚于首回调，不能和其他分段相加。

启动中断时只显示已测得的耗时。记录缺失或损坏不影响安装核对。启动记录不能用来判断游戏窗口何时出现，也不能确认当前操作权限。

## 预览两次结算

以下命令复用[第一个模组](../README.md)的 `TimingDemo` 工程。

在 Creator 根目录执行以下命令。`--preview` 会在独立进程中运行模组代码，拥有当前用户的权限，请只预览可信项目。无需启动游戏或安装 BepInEx。

```powershell
.\riz.cmd dev TimingDemo --offline --preview --once
```

终端会分别打印普通结算和本地谱结算能容纳的文字，并列出各段的状态和行数。第一局提供模拟的 Fast/Late，第二局省略这项统计。以下只摘录文字。

```text
[offline-1] result: Fast 3    Late 1
[offline-1] LOCAL: Fast 3    Late 1
[offline-2] result: 本局未采集到判定数据
[offline-2] LOCAL: 本局未采集到判定数据
```

去掉 `--once` 后试着把 `Fast` 改成 `Early` 并保存。每次生成不同的 DLL 都会启动新进程再跑两局。编译或回调报错后可以继续修改。重复保存相同代码不会重复执行。`--once` 遇到错误会返回非零退出码。

`(empty)` 表示该位置没有可显示的文字。例如，单行 37 个普通英文字母能放进普通结算，放不进本地谱结算。可根据各段的 `Hidden`、`FormatFailed` 或 `OutOfSpace` 排查原因。预览支持场景和局次快照、开局与结束事件、[游玩和暂停文字](SDK.md#在游玩和暂停时显示连击)及 `ctx.Results.AddSection`。不模拟 Unity 画面、逐音符判定或真实输入。模拟成绩不会写入游戏。

## 一起预览两个模组

在同一个 Creator 目录下准备两个可信的 SDK 项目。若已按[游玩和暂停文字示例](SDK.md#在游玩和暂停时显示连击)创建过 `HudDemo`，跳过第一条命令。

```powershell
.\riz.cmd new HudDemo --template hud --id studio.live
.\riz.cmd new OtherHud --template hud --id studio.other
.\riz.cmd dev HudDemo --offline --preview --with OtherHud --once
```

两份项目都注册了名为 `live` 的 HUD 文字。终端用模组 ID 区分它们。在默认顺序下，每局会看到以下两行。总共只有四行，先为每段分配一行，再按注册顺序分配剩余空间。

```text
[offline-1] studio.live GameplayHud/live Attached 3/3
[offline-1] studio.other GameplayHud/live Attached 1/3
```

去掉 `--once` 可以编辑任一项目。保存后，如果编译的 DLL 有变化，预览会在新进程中同时加载两份模组。修改任一份 `plugin.json` 后需要重启命令。编译失败或保存时有新的改动，预览不会混用前后两次的产物。

两个项目应放在互不包含的独立文件夹内，具有不同 ID，并满足下文的单 DLL 与可重载要求。预览只加载指定的两个项目。依赖版本、冲突和启用顺序由框架处理。缺少依赖或必需能力时请按终端提示检查清单。可以把第二个项目换成判定分析模组，检查普通结算和本地谱结算的可用空间。

## 离线预览模组设置

按[让玩家控制是否显示统计](SDK.md#让玩家控制是否显示统计)修改 `TimingDemo` 后，在 Creator 目录运行以下命令。第一条按默认值显示两局结算，第二条模拟玩家在开局前关闭统计。

```powershell
.\riz.cmd dev TimingDemo --offline --preview --once
.\riz.cmd dev TimingDemo --offline --preview --setting wiki.timing/showTiming=false --once
```

终端会列出模组注册的开关、列表和当前值。关闭后应看到 `[settings] wiki.timing/showTiming=false`，原版结算和本地谱结算的对应行都会隐藏。重新执行第一条命令，确认统计恢复。

用一个 `--setting` 传入最多 16 个设置，格式为 `模组ID/设置ID=值`。开关填 `true` 或 `false`，列表填区分大小写的选项 ID。不同设置之间用英文逗号分隔，不加空格，同一个设置只能写一次。配合 `--with` 可以同时预览两个模组。例如，两个项目分别注册了开关 `studio.options/showTiming` 和列表 `studio.other/format`，可以一起试用以下组合。

```powershell
.\riz.cmd dev Options --with Other --offline --preview --setting "studio.options/showTiming=false,studio.other/format=brief" --once
```

工具会先核对所有设置及其可选值，再逐项确认并读回。发现无效值或保存冲突会停止本轮预览。去掉 `--once` 后，每轮重编译都会在新的临时目录里重新应用这些设置。模组启用时注册设置，显示文字时再读当前值，才能看到变化。

预览复用 Player 的设置登记、确认请求和配置保存流程，确认动作由离线宿主模拟。临时配置随预览进程结束清理。命令不会读取或改写玩家设置。只运行可信代码，模组仍有当前用户的权限。原版控件的布局和实际操作需进游戏核对。

## 保存代码时自动编译

刚建好第一个模组，还没装游戏时，在 Creator 目录执行以下命令。

```powershell
.\riz.cmd dev TimingDemo --offline
```

保存 `Plugin.cs` 后，观察终端里的 DLL 指纹。可以把 `Fast` 改成 `Early` 再保存。语法出错时会打印编译错误，修好后继续编译。输出 `No DLL change.` 表示生成的代码相同。按 Ctrl+C 结束。

离线模式只处理 `reloadable` 为 `true`、只含一个 DLL 和清单的托管项目。它忽略 `RIZ_GAME`，不会连接游戏或写入游戏目录。省略 `--preview` 时只编译，不加载模组。更改 `plugin.json` 后要重新运行命令。需要保留产物时用 `riz build` 或 `riz pack`。要看实际结算效果，安装到 Player 后使用下面的开发会话。

### 构建缓存放在哪里

普通 SDK 项目和 be.789 观察插件默认共用 `%LOCALAPPDATA%\RizToolbox\Creator\riz-feed-<SDK 包哈希前 12 位>`。同一份 SDK 只需还原一次相同的引用包。SDK 包内容变化会另建缓存，即使版本号相同。每个项目的代码、插件配置和输出仍独立保存。

要换盘，在运行 `riz` 的终端里设置 `$env:RIZ_CREATOR_CACHE = 'D:\RizCreatorCache'`，请用绝对路径。直接使用 `New-RizMod.ps1` 时，显式传入的 `-RestoreDirectory` 优先。旧项目的 `obj\riz-feed-*` 在使用新版构建成功后可按需清理。正在构建或监听项目时请保留对应缓存。

## 开发中替换托管代码

先按[打开开发面板](Diagnostics.md#打开开发面板)启用 Developer 模式。只使用命令行时，也可以在游戏关闭时将 `BepInEx/RizToolbox/runtime.json` 中的 `mode` 设为 `Developer` 并关闭 `enableProofPlugins`，再从 Steam 启动游戏。要自动应用修改，请在已设置 `RIZ_GAME` 的终端运行以下命令。

```powershell
.\riz.cmd dev TimingDemo
```

命令会先构建一次，然后监听源码变化。使用 `--once` 只处理当前版本，Ctrl+C 结束监听。编译失败时旧版继续运行。监听期间，如果编译时检测到再次保存，工具会显示 `Skipped outdated DLL.`，跳过中间版本，等保存结束后重新编译。重复保存同一份代码时，`No DLL change.` 表示当前模组继续运行。

DLL 改变后，工具备份旧文件，只在原先已启用时执行停用和重新启用。已交给宿主的重载会等待本次回执。宿主明确拒绝替换时恢复旧 DLL。若没收到可靠回执，检查 `BepInEx/RizToolbox/command-result.json` 和 `creator-backups`，确认会话状态后再操作。首次安装、变更清单和非托管扩展需要重启。

### 手动控制重载


在 Developer 模式下关闭验证插件。普通插件模板在 `plugin.json` 里设置了 `"reloadable": true`。这个选项只用于目录名等于插件 ID、文件只有原始清单和一个不超过 32 MiB 的托管 DLL 的外部插件。程序集从内存加载。资源文件、第三方私有库或依赖清单有变化时，移除这个选项，关闭游戏后按常规方式重新部署。

先备份旧 DLL。每一步都检查返回对象的 `Succeeded`，失败时停下并查看 `Message`。使用 `-AwaitActivation` 时，`Message` 给出最终错误，`Receipt` 保留命令刚送达时的状态。运行中重载会被拒绝。**清单和入口保持不变**，只更新已经停用的模组自己的 DLL。

```powershell
./Send-HostCommand.ps1 -GameDirectory $game -Action disable -PluginId wiki.my-mod -WaitSeconds 20
# 用新编译的 MyMod.dll 替换 mods/wiki.my-mod/MyMod.dll 后，执行以下命令
./Send-HostCommand.ps1 -GameDirectory $game -Action reload -PluginId wiki.my-mod -WaitSeconds 20
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId wiki.my-mod -WaitSeconds 20 -AwaitActivation
```

重载只更换内存中的托管实例，磁盘文件由作者管理。校验失败会保留旧实例。成功后旧加载上下文进入卸载流程，新实例保持停用，直到明确启用。若收到超时，先查 `command-result.json`，避免重复请求。示例中的命令在作者包根目录运行，源码仓库中脚本位于 `scripts/`。

## 使用 dotnet 模板手动创建项目

1. 解压本包，在**包含本 README 的目录**打开 PowerShell。
2. 依次执行下面 4 条命令，创建一个叫 `WikiHello` 的示例插件（启用后会读取当前场景并监听场景切换）：

```powershell
dotnet new install ./templates/riz-plugin
dotnet new riz-plugin --name WikiHello --PluginId wiki.hello --output ./WikiHello
dotnet restore ./WikiHello/WikiHello.csproj --configfile ./NuGet.Config --packages ./.packages
dotnet build ./WikiHello/WikiHello.csproj -c Release --no-restore
```

3. **关闭游戏**，把 `WikiHello/bin/Release/net6.0/` 里的 `WikiHello.dll` 和 `plugin.json` 复制到游戏目录的 `BepInEx/RizToolbox/mods/wiki.hello/`。
4. 启动对应版本的 RizToolbox 宿主，按生成项目里的 `README.md` 发送启用命令即可。

### 插件用到了第三方库怎么办？

请先移除清单中的 `reloadable` 再添加私有库。如果插件依赖了自己的第三方 NuGet 包（比如 `Newtonsoft.Json`），构建时加上 `-p:CopyLocalLockFileAssemblies=true`，然后把生成的第三方 DLL 一起放到 `WikiHello.dll` 和 `plugin.json` 旁边即可。

> 注意：**不要**把 `RizToolbox.Sdk.dll`、宿主 DLL 或 .NET 系统库拷进插件目录，这些由宿主统一提供。

### 包内其他目录

- `sdk/`：本次构建的 `RizToolbox.Sdk` 编译引用包（`NuGet.Config` 已自动指向这里，其他第三方包仍从 NuGet 下载）。
- `examples/source/` 与 `examples/packages/`：示例插件的源码与已编译成品，可直接参考。
