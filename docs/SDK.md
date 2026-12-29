# 编写插件包

当前基线为 Windows x64、Steam 27110683、框架 0.4.0 和 SDK 1.8.0。新作者推荐继承 `RizMod`，只在 `plugin.json` 中填写 ID、版本和能力。运行时由宿主绑定清单，`OnEnable(ModContext ctx)` 提供强类型入口。下文的 `IRizPlugin` 是较底层的显式接口，直接使用时仍要让 `Manifest` 和磁盘清单一致。

[Fast/Late 教程](../templates/author-kit/README.md) · [离线预览结算](../templates/author-kit/README.md#预览两次结算) · [调试模组依赖](../templates/author-kit/README.md#查看模组依赖与冲突) · [模板与构建](Authoring.md) · [玩家安装](Player.md) · [当前开发清单和能力查询](ROADMAP-0.4.md)

## SDK 1.8.0

### 在游戏运行时更新模组

在解压后的 Creator 目录打开终端。首次部署前关闭游戏，运行下面三条命令。把 `$game` 换成自己的游戏目录，或先将它设为该目录的路径。

```powershell
.\riz.cmd dev --panel on --game $game
.\riz.cmd new SceneDemo --template mod --id demo.scene
.\riz.cmd install SceneDemo --game $game
```

从 Steam 启动游戏，确认开发面板中已启用 `demo.scene`，停在主菜单或选曲页。编辑 `SceneDemo/Plugin.cs` 中的日志文字并保存，然后执行 `.\riz.cmd dev SceneDemo --game $game --once`。Creator 会备份旧 DLL，停用模组，替换代码并恢复之前的启用状态。再次执行时，如果 DLL 一致，会输出 `No DLL change.`。去掉 `--once` 可以持续监听修改。

热重载适用于已声明 `reloadable` 的单 DLL 模组。更新清单、增加依赖或修改入口时需要重新安装并重启游戏。通过安装器导入的 ZIP 由 Player 管理，请用独立的开发 ID 调试。详见[选曲页热重载记录](validation/steam-27110683-creator-reload-20261221/)。

[请求一次原版操作](../templates/author-kit/README.md#排队调用原版暂停)可用 `ctx.Gameplay.Request`。暂停、继续、重试、跳过和返回共享宿主的控制权。`command.Completion` 给出派发终态，后续场景与新局通过游戏事件确认。需要连续持有控制权时使用 `Acquire` 并显式释放。

SDK 分发目录包含 `API.md` 和 `sdk-contracts.json`。前者按用途列出能力、C# 查询表达式、限制及公开成员，后者可供开发工具检索。两者由打包后的引用程序集和[能力目录](../src/RizToolbox.Sdk/CapabilityGuide.json)生成。Player 和 Creator 使用同一份目录。[离线检查模组声明](Authoring.md)与[查询游戏运行状态](ROADMAP-0.4.md)分别使用 `-SdkDirectory` 和 `-GameDirectory`。

### 与 BepInEx 插件一起调试

[Creator 的 be.789 流程](../templates/author-kit/README.md#离线调试-bepinex-插件)可同时编译一个 BasePlugin 和一个 SDK 模组。默认用相同的两局模拟事件。SDK 一侧使用正常清单和 PluginHost，适合在接入游戏前核对局次关联、回调次数和配置。当前不提供 Unity 对象，也不会把进阶开发包安装为普通玩家模组。

收到 [be.789 开发 ZIP](../templates/author-kit/README.md#试跑收到的插件-zip) 后，用 `riz doctor --package <ZIP> --from <BepInEx> --json` 检查包内声明、入口、依赖和 DLL 指纹。确认来源可信后，可用 `riz dev <ZIP> --offline --from <BepInEx>` 在独立进程试跑。原生库需要逐次指定 `--allow-native`。试跑结束后不保留配置。

重试后出现重复回调或漏记结算时，使用 [`--replay <会话目录>`](../templates/author-kit/README.md#用游戏记录回放一次重试)。SDK 的 `dev --offline --preview` 和 be.789 的 `dev --offline --from` 都能按原顺序回放已保存的 `GameSceneChanged`、`RunStarted` 和 `RunFinished`。只传递这三类事件，保留局次编号和可空的判定统计。逐帧数据、输入和实际画面仍需在游戏中验证。

游戏仍在运行时，用 [`riz dev <项目> --follow <游戏目录>`](../templates/author-kit/README.md#边玩边查看回调) 观察当前这一次启动。Standard 和 Developer 均可使用。模组在 Creator 的独立进程中接收上述三类事件，游戏退出后观察结束。观察接口只提供事件快照，不提供 Unity 对象或写入成绩的操作。

可以用 [Creator 的 C++ 模板](../templates/author-kit/README.md#调用自己的-c-库)在独立进程中调试带 Windows x64 私有 DLL 的 BasePlugin。普通 SDK 模组、Player 和热重载均不加载此类开发包。

### 查找原版能力

在 Creator 中运行 `.\riz.cmd doctor --capability riz.gameplay.controls`，或者在编辑器中输入 `ctx.Gameplay`。普通模组仅需在 `plugin.json` 声明依赖。SDK 1.8.0 有 50 个强类型服务入口，另有 13 个按操作细分的能力 ID，可使用 `ctx.Optional<T>(id)`。`riz.practice` 仅预留，不提供服务。仅声明 `riz.runs.read` 时用 `ctx.LiveRun` 读当前局次，`ctx.Run` 对应 `riz.runs`。向已有 SDK 组件传递 `ctx.Scope` 时，它仍使用当前模组的权限和生命周期。

| 要查看的内容 | 使用方式 |
| --- | --- |
| 目标版本、原版入口、场景、读写和恢复条件 | `SdkCapabilityGuide.Find(id)`，未知 ID 返回空 |
| 当前会话有没有服务、来自哪个版本、有哪些操作 | 声明 `riz.capability-metadata` 后调用 `ctx.Capabilities.Describe(id)` |
| 当前服务能否执行某个动作 | 查询该服务的支持状态，执行后检查回执 |
| 需要时才读取的可选服务 | 检查 `ctx.Optional<T>(id).Available`，不可用时只关闭相关功能 |

`CapabilityGuideEntry.Score` 只描述对应接口可能产生的效果。`Conditional` 要结合实际操作判断，`Isolated` 涉及的游玩必须独立结算。`Neutral` 不为模组的其他行为担保。静态说明不授予成绩提交权限。

[ModManager 示例](../templates/author-kit/samples/ModManager/Plugin.cs)通过 `ctx.Menu.AddSettingsButton` 和 `ctx.UI.ShowMenu` 在主菜单和选曲页的原版设置中增加入口。服务 `ctx.InstalledMods` 对应 `riz.mods.installed`。`Read()` 返回注册快照，`RequestActivationAsync` 使用原版确认框，回执区分等待和运行。启停还要求 `riz.scenes` 和 `riz.ui.windows`。不要同步等待，也不要用旧快照对同 ID 的新包操作。

在仓库根目录运行以下命令，可以用保存的能力快照检查这个模组声明的 SDK 范围、必需能力和原版操作。作者包也带有同名脚本和 `samples`，请在解压目录运行。`-Overview` 还能在同一份宿主状态中展示模组与场景，实际启用仍由宿主检查依赖和互斥关系。

```powershell
$report = ./scripts/Get-RizCapabilities.ps1 -StatusPath ./status.json -PluginManifest ./templates/author-kit/samples/LiveInfo/plugin.json
$report.plugin.sdkInRange
$report.plugin.required | Format-Table id,state,verification,reason
```

- `IDataSnapshotService.GetCharts` 在同一个数据版本中返回 `Artist`、`Designer`、`MaxHit`、`MaxScore`、`IsFavorite` 和 `HarderDifficultyUnlocked`。后两项取自原版歌曲对象，同曲多个谱面共享。缺数据时为 null。高难度解锁条件与购买状态和开局资格分别判断。
- 请求 `riz.runs.read`，通过 `IGameStateService.GetSnapshot().Value?.Live` 读取实时值。仅首次读取时访问该采样周期的原版对象。切换局次、对象失效或未开局时可以为空。左右显示保留原版文本和枚举值。ComboScore 只是连击分，RawPercent 不能直接当准确率。完整分数使用关联的 `RunFinished.Score`。
- 暂停菜单可提交 `GameplayControlAction.Back`。该操作使用原版 PauseUIControl.Back，确认离开需观察后续生命周期。Retry 在暂停菜单使用，Skip 在游玩中使用。三者都会释放独占操作租约。命令行探针同样接受 `back`、`retry`、`skip`。
- `Send-HostCommand.ps1 -Action enable -PluginId <id> -WaitSeconds 30 -AwaitActivation` 可等按需模块就绪，原始命令回执保留在 Receipt。没有该开关时 waiting 只表示已接受启用意图。
- 只引用 SDK 的项目见[独立示例](../templates/author-kit/samples/)。[开发面板](Ui-input-navigation.md#按需查看原版界面层级)按需读取原版层级。用 [`riz new HudDemo --template hud --id studio.live`](../templates/author-kit/README.md#在游玩和暂停时显示连击) 创建 LiveInfo 项目，执行 `riz dev HudDemo --offline --preview --once` 即可检查 HUD、暂停和结算文字的排版。LiveInfo 用 [`ctx.UI.AddHudSection` 和 `AddPauseSection`](Ui-input-navigation.md#游玩-hud-和暂停菜单) 显示同一局的原版计数，JudgementAnalysis 按真实单位筛选偏差，HookMonitor 配对原版调用，PlayKeys 使用 F6 暂停与恢复、F7 从暂停菜单重试。SongBrowser 和 Theme 复用基础模组源码，分别演示原版选曲和颜色恢复。作者包构建会一同复制所需源文件。示例均为可选安装。
- 在 `LevelList` 上通过 `IGameNavigationService.SelectOfficialEasy(chartId)` 请求选曲。用 `IOfficialChartSelectionService.ReadCurrent()` 核对原版卡片，玩家确认后再调用 `PlaySelectedOfficialEasy(chartId)`。仅支持当前曲包内的官方 EASY，返回成功只确认原版处理函数已接收。见[查询与选曲](Basic-plugins.md#查成绩和切换官方谱面)。
- 当全部游玩观察者停用后，重新观察相同场景、相同曲目的播放状态会发出 `SnapshotChanged` 并分配新的观察标识。旧标识不能继续发送控制命令。监听 `IGameLifecycleService` 时先读 `InitialSnapshot`，再接收后续变化。

SDK 1.6.0 可在玩家确认后提交插件刚显示的官方谱面。宿主会比对谱面、场景和卡片身份，再核对当前原版按钮条件。 [官方 Play 用法](Ui-input-navigation.md#按已显示谱面提交官方-play)

SDK 1.4.0 可按需读取 `LevelList` 中卡片当前选中的官方谱面。可核实的原版 Play 按钮状态单独返回。 [读取条件和返回字段](Ui-input-navigation.md#读取选曲页的当前官方谱面)

以下接口和预览命令可用于排查模组在游戏中的实际表现。

- 用 `ctx.Developer.ReadVolumes()` [查看四项原版音量的当前值、基线和覆盖来源](../templates/author-kit/README.md#查看原版音量和覆盖来源)。仅限开发模式的主线程。读取不会重新应用覆盖。
- 用 `ctx.Menu.ReadButtons()` [查看原版菜单按钮状态](Ui-input-navigation.md#查看原版菜单按钮状态)。注册被受理后仍可能在等待选曲页加载。开发模式下可在 F10 的「界面」页按模组查看。
- 两个模组共用 HUD、暂停或结算区域时，使用 [`riz dev --offline --preview --with`](../templates/author-kit/README.md#一起预览两个模组) 同时加载两个 SDK 项目，按模组 ID 检查每段文字的显示状态和行数。
- 通过 [`--setting wiki.timing/showTiming=false`](../templates/author-kit/README.md#离线预览模组设置) 测试玩家切换选项后的文字。预览只使用临时配置。普通 SDK 与 be.789 项目按 SDK 包指纹[共用还原缓存](../templates/author-kit/README.md#构建缓存放在哪里)。
- 用 `ctx.UI.ReadTextSections()` [检查原版界面上的文字](Ui-input-navigation.md#查看文字挂载状态)。按模组、位置和注册 ID 查看游玩 HUD、暂停菜单和结算区域最近一次排版的结果，区分未显示、行数被压缩、格式错误和空间不足。
- 用 `ILocalCatalogSelectionService.CheckPlaySupport()` 判断当前宿主是否提供本地开局，再读取 `LocalSongChartSnapshot.HasPlaybackContent` 检查谱面内容。Steam 27110683 普通包返回 `OperationUnsupported`，仍可注册和选择。
- 玩家点击某个目录项时，把当时显示的曲目快照和谱面 ID 传给 `ILocalCatalogSelectionService.SelectRevision`。曲目在此期间更新时，按返回的错误刷新目录。实际开局看选中项的 `RequestPlay` 回执。
- 显示游玩控制按钮时，读取该动作的 `GameplayControlAvailability.StateReadiness`。有成功的就绪采样时可以启用按钮，采样失败时可以显示具体原因；空值表示尚无该项采样。执行时仍需处理场景或控制器变化。

- 「本地谱入口」通过 `riz.services` 发布 `ILocalSongBrowser`。从 `ctx.Mods.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query)` 解析并核对提供者。`ReadScore` 读最佳和最近成绩，`ShowChart` 在原版选曲页定位，不申请游玩。可参考[读取本地成绩](../templates/author-kit/README.md#在自己的模组读取本地成绩)。
- 自定义本地曲卡可用 `IUiWindowHandle.CheckSongListAccess()` 检查焦点。返回 `Conflict` 时保留曲卡，稍后刷新。`UiSongList.LocalRecord` 必须与所选难度的 `ScoreKey` 匹配。`LastResult` 仍只表示本次精确版本的游玩回执。

模块和接口的实机验收进度见[开发清单](ROADMAP-0.4.md)。

子作用域使用见 [作用域与取消](Scopes.md)，会话诊断见 [诊断文档](Diagnostics.md)。接口存在不等于当前游戏提供服务；应查询具体 capability 和失败原因。[早期兼容研究](SDK-compatibility.md)保留其历史证据，不作为未发布阶段的合同冻结承诺。

游戏角色的颜色接入见[轨道与音符外观](Game-appearance.md)，近期采样区间内的时间转换见[玩法时间](Gameplay-primitives.md)。外观修改使用共享目标和覆盖租约，时间转换受当前局与采样区间约束；具体支持范围与实机验收分别列出。

当前程序集绑定版本为 `1.0.0.0`；这是当前构建值，不是历史 API 或二进制兼容承诺。清单按实际 `SdkInfo.Version` 和范围执行加载检查。开发时使用与当前候选一致的 SDK 和目录包格式；接口调整后重新编译并核对清单。验收应证明当前插件正常加载，并对错误 SDK 范围、共享类型身份、服务合同或包格式给出清楚诊断与拒绝；版本号相同不能替代合同验证。

`OperationResult` / `OperationResult<T>` 的 `Error` 是 `OperationError(Code, Message, CapabilityId, TargetId, Retryable)`。失败分支按 `Error.Code` 或 `KnownCode` 处理；消息用于显示，不解析消息前缀。`context.GetService<T>`、跨插件 Lookup/Watch 和目标查询也返回同一错误对象。工厂、状态约束和完整代码目录见 [操作错误](Operation-errors.md)。当前合同没有文本 `Fail` 或旧结果构造重载；使用这一候选的 SDK 重新编译插件。

## 在选曲时查看播放控制准备状态

任意跳转暂不支持。启动游戏时显式传入 `--riztoolbox-playback-rate` 后，需要变速的模组可以在主线程每次刷新加载界面时调用 `IGameplayControlService.GetPlaybackPreparation()`。尚未开局时也能读取。查询只读取当前进度，SDK 会在后续的宿主帧推进准备工作。

| 返回阶段 | 模组可以显示的状态 |
| --- | --- |
| `Pending` | 等待开始准备 |
| `CheckingFiles` | 正在校验运行组件 |
| `PreparingRuntime` | 正在接入游戏播放系统 |
| `Ready` | 通用组件已就绪，可以结束模组自己的预加载提示 |
| `Unavailable` | 本次查询时组件缺失、宿主已关闭或此平台未提供播放控制 |

进入歌曲后，仍要读取 `GetState()` 成功结果里的 `Operations`，判断当前曲目的变速是否可用。等待下一帧时把控制权还给游戏。手动点击游戏的 PLAY 仍使用游戏原有的开局流程。

若模组需要等候再开局，可在玩家点播放时保存当时显示的谱面快照，逐帧查询准备状态，遇到 `Ready` 后调用 `SubmitOfficialPlay(expected)` 一次。玩家取消或更换选曲时丢弃请求，遇到 `Unavailable` 时结束等待并显示原因。每首歌自己的音源要在开局后才能取得，倍率还要等待该局首次暂停的读回。[双曲实测记录](validation/stock-playback-20261128/stock-preload-two-songs-20261203.json)

## 从面板插件开始

```csharp
using System;
using RizToolbox.Sdk;

namespace Wiki.Hello;

public sealed class HelloPanel : IRizPlugin
{
    public PluginManifest Manifest => new(
        "wiki.hello", new Version(0, 2, 0), new Version(1, 5, 0),
        MaxSdkExclusive: new Version(2, 0, 0),
        RequiredCapabilities: new[] { CapabilityIds.Ui });

    public void Enable(IPluginContext context)
    {
        var ui = context.GetService<IUiService>(CapabilityIds.Ui);
        if (!ui.Available) throw new InvalidOperationException(ui.Error?.Message);
        var created = ui.Service!.CreatePanel(new PanelDefinition(
            "main", "Hello", "A plugin using the shared SDK"));
        if (!created.Success) throw new InvalidOperationException(created.Error?.Message);
        // 面板已由宿主自动登记，Disable 后自动释放。
    }

    public void Disable() { }
}
```

宿主将本地面板 ID `main` 变为 `wiki.hello/main`。其他插件可使用相同本地 ID。返回的 `IPanelHandle.Id` 为完整 ID，图标资源键为 `ui.panel/<完整ID>/icon`，本例为 `ui.panel/wiki.hello/main/icon`。

把入口 DLL 和清单放入独立目录：

```text
BepInEx/RizToolbox/mods/wiki.hello/
  plugin.json
  Wiki.Hello.dll
  私有依赖 DLL（如有）
```

`plugin.json` 使用以下平铺字段，属性名区分大小写，入口类型含完整 namespace：

```json
{
  "id": "wiki.hello",
  "version": "0.2.0",
  "entryAssembly": "Wiki.Hello.dll",
  "entryType": "Wiki.Hello.HelloPanel",
  "minSdk": "1.8.0",
  "maxSdkExclusive": "2.0.0",
  "dependencies": [],
  "requiredCapabilities": ["riz.ui"]
}
```

清单必须与类的 `Manifest` 一致，包括版本、SDK 范围、依赖和能力。`entryAssembly` 是包内相对路径，子目录用 `/`，禁止绝对路径和 `..`。未知/重复 JSON 属性、缺失字段、重复插件 ID、非法入口会产生包诊断。ID 使用小写 ASCII 字母、数字、点、下划线和连字符，最多 128 字符。

依赖另一个插件时，JSON 与代码声明相同范围，例如：

```json
"dependencies": [
  { "id": "wiki.base", "minVersion": "0.2.0", "maxVersionExclusive": "1.0.0" }
]
```

代码对应 `Dependencies: new[] { new PluginDependency("wiki.base", new Version(0, 2, 0), new Version(1, 0, 0)) }`。插件依赖控制版本与生命周期，不共享该插件的私有程序集。

每包有独立加载上下文，私有依赖只从本包解析，允许不同包携带同名不同版本库。宿主共享 SDK，其程序集身份必须与编译引用精确匹配；包内不要复制 SDK、Core、Loader、Runtime、Adapter、Hosting 或 .NET 框架 DLL。私有 DLL 的名称、版本与引用必须相符。旧平铺 DLL 不加载。Developer 模式下可显式重载已停用的单 DLL 模组，见[作者包重载流程](../templates/author-kit/README.md#开发中替换托管代码)。其他包改动后需要重启游戏。

## 生命周期、线程与清理

`Enable`、`Disable`、事件和扩展点回调在 Unity 主线程执行。宿主检查 SDK、依赖版本、依赖环和必需能力，按依赖顺序启用、逆序停用。状态包含 Disabled、Waiting、Enabled、Faulted，`status.json` 还提供 `DesiredEnabled` 和原因。

能力未就绪时保留启用意愿并等待，能力出现后任意满足条件的插件都能启动。能力撤回会停用依赖者并清理作用域；用户明确停用后不会被能力恢复自动启动。同步故障进入 Faulted，需显式 enable 重试。启用失败只回滚该次新启动的依赖。

`GetService<T>` 返回绑定启用作用域和能力代次的服务视图。面板、纹理/颜色覆盖及扩展点订阅自动归属，省略 `Own` 仍会清理。`context.Events.Subscribe<T>` 也自动取消订阅。插件自建 `IDisposable` 可交给 `context.Own(...)`，重复登记同一对象不会重复归属。

停用先令作用域失效和取消排队工作，再逆序释放资源；旧服务、句柄和回调不能继续修改游戏。重新启用创建新作用域并重新获取服务。主动提前 Dispose 在主线程执行。

后台处理先复制普通 DTO，通过 `context.MainThread.InvokeAsync(...)` 返回主线程访问游戏。队列有上限，停用后排队请求取消或失败；主线程不可同步等待队列中的任务。避免 `async void`；后台任务异常和取消由插件自行处理。

## 插件配置

配置只访问当前插件目录，仍需有效作用域和主线程：

```csharp
public sealed record Options(string Greeting = "Hello");

// 在 Enable 或其他主线程回调内：
var loaded = context.Configuration.Load("settings", () => new Options());
if (!loaded.Success) throw new InvalidOperationException(loaded.Error?.Message);
var options = loaded.Value!;
var saved = context.Configuration.Save("settings", options);
if (!saved.Success) throw new InvalidOperationException(saved.Error?.Message);
```

本例写入 `BepInEx/RizToolbox/config/plugin-wiki.hello/config-settings.json`。配置名为 1–64 位 ASCII 字母、数字、连字符或下划线，首位必须为字母或数字；不要传路径或扩展名。文件不存在时返回默认值，非法 JSON、null 内容和超过 1 MiB 的文档返回错误。保存采用临时文件与原子替换。

## 服务和能力

`GetCapability(id)` 提供状态和原因，`GetService<T>(id)` 使用对应 SDK 接口，不请求实现类。能力撤回或替换使旧服务视图失效，应重新获取。

| 接口 | 能力 | 范围 |
|---|---|---|
| `ICatalogService` | `riz.catalog` | `GetCharts()`：谱面/歌曲 ID、名称、难度等级和数值评级 |
| `IScoreService` | `riz.scores` | `GetBestScoresSnapshot()`：历史最佳成绩，未知 PlayedAt 为 null |
| `IUiService` | `riz.ui` | 创建面板，返回句柄支持 SetText/Dispose |
| `IResourceService` | `riz.resources` | 已注册工具面板图标 PNG 覆盖 |
| `IGameResourceService` | `riz.game-resources` | 真实游戏 Image 颜色目标与覆盖 |
| `IGameStateService` | `riz.scenes` 或 `riz.runs` | `GetSnapshot()`：Scene、RunId、ChartId、IsPlaying |
| `IExtensionService` | `riz.extensions` | 查询和订阅准确版本、负载类型的观察点 |
| `IDataSnapshotService` | `riz.data.read` | 修订、分页和取消；[数据实际证据](validation/foundation-runtime-20261019/README.md) |
| `IGameLifecycleService` | `riz.lifecycle.observe` | [统一会话、局和场景修订](Lifecycle.md)，不补造历史开始或取消 |
| `IHookService` | `riz.hooks.observe` | [精确只读方法观察](Exact-hooks.md)，按需连接判定、暂停、继续、重试、暂停菜单返回和跳过 |
| `IGameplayJudgementService` | `riz.gameplay.judgements` | [逐音符判定](Judgement-observation.md#在-mod-中使用)，用 `ctx.Judgements` 读取音符身份、判定前后计数和偏差单位。原版结算的 Fast / Late 另见 `RunFinished.Timing` |
| `IGameplayClockService` / `IGameplayControlService` | `riz.gameplay.clock` / `riz.gameplay.controls` | [独立时间源和实验控制](Gameplay-primitives.md)，未验证时间映射不冒充秒 |
| `IRunModificationService` | `riz.gameplay.modifications` | [有界只读修改记录](Run-modifications.md)，未知关联保留 null |
| `IVisualResourceService` | `riz.visual.sprites` / `.fonts` / `.materials` | [独立视觉模块](Visual-resources.md)，材质参数仍未开放 |
| `IOwnedUiService` / `IInputActionService` / `IGameNavigationService` | `riz.ui.windows` / `riz.input.actions` / `riz.navigation.menu` | [自有 UI、框架输入和受限导航](Ui-input-navigation.md) |
| `IOfficialChartSelectionService` | `riz.navigation.official-chart-selection` | [按需读取当前官方谱面、Play 按钮状态和本曲各难度最佳成绩](Ui-input-navigation.md#读取选曲页的当前官方谱面) |
| 音频与本地内容接口 | `riz.audio.*` / `riz.content.*` | [具体格式、替换点和限制](Audio-content.md)，非任意新曲包加载器 |
| `IGameSettingsReadService` / `IGameSettingsOverrideService` | `riz.settings.read` / `.override` | [实际 getter 与 slider 范围租约](Game-settings.md) |
| `IGameSettingsChangeService` | `riz.settings.changes` | [可选初始快照与设置修订订阅](Game-settings.md#订阅完整设置修订)，一秒采样，作用域/provider 代次失效 |
| `ILocalCatalogProviderService` | `riz.content.local.catalog` | [精确资源修订的 LOCAL 歌曲登记](Audio-content.md#登记-local-曲目并描述播放-metadata)；可选 Playback 为作者声明，不授播放权限 |
| `ILocalCatalogSelectionService` | `riz.content.local.selection` | [选择与 RequestPlay](Audio-content.md#从当前选择请求播放)、[单局结算](Audio-content.md#读取自己发起的-local-单局结算)和[返回与重试](Audio-content.md#从-local-结算返回或重试) |
| `IPluginStorageService` / `IPluginLocalizationService` | `riz.plugin-storage` / `riz.localization` | schema 配置、Data/Cache、独立语言表 |
| `IPluginServices` | `riz.services` | [跨 ALC 共享契约](Inter-plugin-services.md) |
| `IPerformanceService` | `riz.performance.read` | [有界回调窗口](Performance.md)，不是整帧或 GPU 时间 |

数据按谱面 ID 关联，不按显示歌名合并。RawCompletion 保留游戏原值，不预设百分数单位。`riz.practice` 当前不可用。

## 强类型观察点

```csharp
// 在两份 Manifest 中声明 riz.extensions、riz.runs。
var lookup = context.GetService<IExtensionService>(CapabilityIds.Extensions);
if (!lookup.Available) throw new InvalidOperationException(lookup.Error?.Message);
var subscription = lookup.Service!.Subscribe(GameExtensionPoints.RunFinished, result =>
{
    context.Log.Log(LogLevel.Info,
        $"Run {result.RunId}: chart={result.ChartId}, score={result.Score}, miss={result.Miss}");
}, priority: 10);
if (!subscription.Success) throw new InvalidOperationException(subscription.Error?.Message);
// 订阅已自动归属启用作用域。
```

`GetAll()`、`Describe(id)` 查看适配器实际注册的观察点。ID、Version 和负载类型必须匹配；不存在或不匹配返回失败。高优先级先调用，同优先级按注册顺序。同步异常归属到插件，由宿主停用，其他订阅继续执行。

| 声明 | ID / 版本 | 负载 |
|---|---|---|
| `GameExtensionPoints.SceneChanged` | `game.scene.changed` / 1.0.0 | `GameSceneChanged(PreviousScene, Scene)` |
| `GameExtensionPoints.RunStarted` | `game.run.started` / 1.0.0 | `RunStarted(RunId, ChartId)` |
| `GameExtensionPoints.RunFinished` | `game.run.finished` / 1.0.0 | `RunFinished` 单局分数、完成率及各判定计数 |

本批每 250 ms 读取实际活跃场景、当前 LevelInformation 对应的 ProgressControl `isPlaying && timeReady` 播放标记和结果屏幕的新 `InsideLevelResult`。仅真正观察到该播放标记后生成 RunId；`levelBegan` 单独不足以证明开局。控制器销毁后保留关联直到可靠结束或后续新游玩。初始现成结果只建立基线，不重放完成事件；无法取得的 ChartId 保持 null。

Perfect、MaxPerfect 分别读取游戏各字段，不合并为历史成绩中的 Hit；Bad、Miss、Crashed、Skipped 同样复制单局值。采样不能保证捕获两次观察之间的短暂状态，不支持修改参数、跳过原方法或替换返回值。`FrameUpdate` 由 Unity tick 发布，ElapsedSeconds 是单调时间。旧 `RunCompleted` 保留但不发布。

开局、结算与重试需真实游玩验收，离线状态机或菜单启动不能替代该项验证。

## 真实游戏颜色资源

在两份清单中声明 `riz.game-resources`。就绪后可枚举游戏自身的 Image 目标，工具创建的 UI 会被排除：

```csharp
var lookup = context.GetService<IGameResourceService>(GameCapabilityIds.Resources);
if (!lookup.Available) throw new InvalidOperationException(lookup.Error?.Message);
var targets = lookup.Service!.GetTargets();
if (!targets.Success || targets.Value!.Count == 0)
    throw new InvalidOperationException(targets.Error?.Message ?? "No game menu target is available.");
var applied = lookup.Service.OverrideColor(new GameColorOverrideRequest(
    targets.Value[0].Key, new ResourceColor(0.2f, 0.7f, 0.9f, 1), Priority: 10));
if (!applied.Success) throw new InvalidOperationException(applied.Error?.Message);
```

目标包括会话内的 `game.ui/image/<instanceId>/color`，游戏主菜单控制器就绪时还提供 `game.menu/button/<pageIndex>/color` 别名。同一对象所有别名共享一个覆盖栈；Kind 是 `unity.image.color`。请枚举目标而非跨启动保存实例 ID。高优先级生效，同优先级后注册者生效。释放恢复下一层，全部释放恢复捕获的颜色基线。覆盖句柄自动清理，也可提前 Dispose。未被覆盖的目标不会在停用时回写旧颜色。RGBA 必须为有限的 0–1 数值。

Adapter 检查对象存活并写后读回；场景目标销毁后旧覆盖失效，重新发现的对象建立新目标和基线。插件应处理目标不可用，不假定任意场景都有资源。`example.color-low`、`example.color-high` 两个独立包用于检验同目标覆盖与逐层恢复。

工具面板图标仍调用 `IResourceService.OverrideTexture`，使用完整面板 ID 对应的键。只支持 RGB/RGBA8、非交错 PNG，每边不超过 64 像素，并校验长度、CRC 和像素量；不承诺任意游戏纹理、音频或 AssetBundle 替换。

## 适配和验收

宿主以 `profiles/*.json` 的 GameAssembly 指纹选择已验证构建。Runtime 集中桥接，Adapter 维护游戏类型、字段、签名和能力。可选符号缺失关闭对应能力，关键符号失败停止适配。当前只支持已核验的 Windows x64 构建，更新后需重新核验。

开发时先检查包诊断、能力和 DesiredEnabled，再检查生命周期日志。当前合同验收至少包括同一候选 SDK 编译插件正常运行、错误合同拒绝、能力晚就绪、停用后旧服务/回调失效、不同私有依赖共存，以及两个独立包覆盖同一真实目标并依次释放。游戏版本指纹、真实 ABI、线程和资源生命周期检查仍须执行。真实开局、结算和重试另行运行游戏验证，结果记录到任务清单和证据，不能以接口存在判定通过；历史兼容证据不替代当前合同的验证。
