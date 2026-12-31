# RizToolbox Creator 1.8.0

Creator 为 Steam 27110683 的 Player 0.4.0 提供 SDK、模板、源码和开发命令。作者需要 [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0) 和 PowerShell 7.2 或更高版本。玩家只安装 Player。

### 核对已安装的 Player

在 Creator 目录运行 `.\riz.cmd doctor --game "D:\SteamLibrary\steamapps\common\Rizline"`，路径换成自己的游戏目录。命令只读取安装记录和文件，显示 Player 类型、清单指纹和 be.789 观察插件的安装状态。它不会启动游戏、修复文件或改写插件收据。

普通 Player 会与 `sdk/player-build.json` 中的运行时逐项比对。LOCAL 版使用单独验证的引擎，按自己的安装记录检查文件，并与 Creator 比对 SDK 和游戏配置。文件缺失或被修改时先用原版型安装器修复。遇到构建不一致时，请下载同一批次的 Player 和 Creator。已安装的观察插件仍需在游戏中确认回调。

若有 `BepInEx/RizToolbox/runtime-startup.json`，`doctor --game` 还会显示最近一次启动记录的进程 ID 和记录时间（UTC）。这条记录可能来自更新前的版本。进程启动到托管入口的耗时由系统时间估算。托管入口到宿主首回调、宿主初始化、首个 Tick 分别使用单调计时。传输附着也从托管入口计时，可能早于或晚于首回调，不能和其他分段相加。

启动中断时只显示已测得的耗时。记录缺失或损坏不影响安装核对。启动记录不能用来判断游戏窗口何时出现，也不能确认当前操作权限。

---

## 第一个模组 · 在原版结算页显示 Fast / Late

打开 [TimingReport](samples/TimingReport/Plugin.cs)。项目只引用公开 SDK。模组的 ID、版本和依赖只写在 [plugin.json](samples/TimingReport/plugin.json) 里。

```csharp
using RizToolbox.Sdk;

namespace TimingReport;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        ctx.Results.AddSection("timing", result =>
            result.Timing is { } t ? $"Fast {t.Fast}    Late {t.Late}" : "本局未采集到判定数据"
        ).OrThrow();
    }
}
```

1. 在解压后的 Creator 目录运行 `.\riz.cmd new TimingDemo --template timing --id wiki.timing`，按下文[预览两次结算](#预览两次结算)。执行 `.\riz.cmd pack TimingDemo` 后，成品在 `TimingDemo/bin/packages`。
2. 关闭游戏，执行 `.\riz.cmd install TimingDemo --game 'D:\SteamLibrary\steamapps\common\Rizline'`，替换成自己的游戏目录。
3. 启用 `wiki.timing`，用普通曲目完成一局。原版结算页的重试按钮旁会请求展示这一行。本地谱会打开原版结算页，在曲师名后显示摘要。当前布局依据 Steam 27110683 的场景制作，实际画面仍待核对。
4. 换一首曲目，确认统计显示的是新一局的数据。停用模组时宿主会移除这一行。如需提前移除，在主线程保存 `OrThrow()` 返回的句柄并调用它的 `Dispose()`。

如果 `riz build` 或 `riz pack` 提示 `Missing entry type 'TimingDemo.Plugin'`，请核对 `Plugin.cs` 中的 `namespace TimingDemo;` 和顶层类 `Plugin`，大小写要与 `plugin.json` 的 `entryType` 完全一致。普通 SDK 模组编译后会检查 DLL 里的类型名，无需运行模组。单独执行 `riz check` 不做这项编译检查。

`riz.runs` 提供原版结算快照，`riz.ui.windows` 提供原版界面挂载。两项均写入 `requiredCapabilities`。只看汇总无需逐音符采集。计数来自游戏最终的 `early` 和 `late`，缺失或异常时 `Timing` 为空。重试或退出没有产生原版结算时不会补造一份。

每个回调处理一个不可变快照，返回单行纯文本或 `null`。官方曲目的结算摘要最多占 64 个 UTF-16 代码单元，本地谱最多占 36 个。超长、含换行或富文本标记的行会跳过。挂点不可用时查看日志，不会弹出调试窗口。

### 让框架管理注册

结算行是这个模组的主要功能。调用 `OrThrow()` 后，注册失败会中止本次启用，宿主会撤回已登记的资源。可选功能可以先检查 `Success`，根据 `Error.Code` 决定是否继续。

如果你的模组还需要观察逐音符判定，在 `plugin.json` 的 `requiredCapabilities` 中加入 `riz.gameplay.judgements`。将下面这一行放进 `OnEnable`，并在模组中实现 `void OnJudgement(GameplayJudgementObservation note)`。

```csharp
ctx.Own(ctx.Judgements.Subscribe(OnJudgement));
```

`Own` 会检查注册结果，把释放句柄的工作交给本次启用的作用域。同一对象只登记一次。只需结算汇总时可以省略这项订阅。

### 回看上局判定

启用 [JudgementAnalysis](samples/JudgementAnalysis/Plugin.cs) 后游玩一局，回到主菜单或选曲页，打开「设置 → 上局判定」。关闭日志或结算行仍可回看。示例只要求逐音符观察服务。结算、界面、模组设置和场景服务均为可选。用 `ctx.Menu.AddSettingsButton` 注册按钮，点击时才调用 `ctx.Menu.ShowMessage`。与 TimingReport 同时启用会重复显示 Fast / Late。

每局只保留一份汇总，重试时换新，停用时释放。按会话和局次核对来源。

- 「原版结算」的 Fast / Late 来自 `RunFinished.Timing`。缺失时，结算行提示暂无原版计数。回看时可显示「末次采样」，即最后一对均为非负数的 `CountersAfter.Early` 和 `Late`。真实的零会保留，缺失的计数不会补零。
- 偏差只统计原方法已返回、有音符身份、类型为 `MeasuredTimeDifference`、单位为 `Seconds` 的有限值。按绝对值比较单精度秒，30、60、90 ms 边界各归入右侧一档。当前 Steam 27110683 返回 `RawGameUnits`，因此即使有原版 Fast / Late，也可能只看到「暂无可换算为毫秒的偏差」。单位未确认、非计时和无效的次数分开列出。

### 让玩家控制是否显示统计

在 `plugin.json` 中添加 `"optionalCapabilities": ["riz.mods.installed"]`。在 `OnEnable` 中将原来的结算注册替换为以下代码。

```csharp
var show = ctx.Settings.AddToggle("showTiming", "结算显示 Fast / Late", true).Value;
ctx.Results.AddSection("timing", result =>
{
    if (show?.Value == false) return null;
    return result.Timing is { } t
        ? $"Fast {t.Fast}    Late {t.Late}"
        : "本局未采集到判定数据";
}).OrThrow();
```

从主菜单或选曲页打开「设置 → 模组 → 已安装」，选择已启用的模组，打开「模组设置」。玩家确认后，宿主将值写到这个模组的配置目录。结算回调每次读取开关的当前值，无需轮询。停用会移除菜单项，再启用时读回保存值。没有管理服务时，这个示例仍会显示统计。若选项必须可用，检查 `AddToggle` 的 `Success` 与 `Error` 后再决定是否启用相应功能。

每个模组最多公开 32 个设置，开关和列表共用限额。ID 在模组内忽略大小写，请保持稳定，只用 1 到 40 个英文字母、数字、短横线和下划线。中文标签最多 40 个字符，可以更改。`toggle-` 和 `choice-` 前缀分别用于保存开关和列表选项。游戏原生音量等读数仍用 `ctx.Settings.Read`，需要另行声明 `riz.settings.read`。

### 给玩家一组选项

像 [SongScores](samples/SongScores/Plugin.cs) 一样，在 `plugin.json` 的 `optionalCapabilities` 声明 `riz.mods.installed`。在 `OnEnable` 中注册列表，实际执行功能时读取选择。

```csharp
var display = ctx.Settings.AddChoice("display", "查分显示", "all",
    new("all", "全部难度"),
    new("current", "当前难度"),
    new("unfinished", "未通关或无记录"));

// 在查分按钮的回调中调用这个函数，每次都读最新选择。
string ReadDisplay() => display.Value?.Value ?? "all";
```

原版列表容纳 2 到 4 个选项。每项的 ID 和文字都要唯一，显示文字最长 32 个字符。持久化保存 ID。翻译、改名或换顺序时保持 ID 的拼写不变。删除了玩家原先选择的 ID 时，注册返回 `ConfigInvalid`，原配置会保留。开发者可以处理这个错误，或像上例一样采用默认显示方式。

### 排队调用原版暂停

在 `plugin.json` 的 `requiredCapabilities` 中声明 `riz.gameplay.controls`。从主线程的按钮或快捷键回调调用下面的方法。`pending` 由模组实例持有。

```csharp
private IGameplayControlCommand? pending;

private void Pause(ModContext ctx)
{
    if (pending is { Completion.IsCompleted: false }) return;
    var controls = ctx.Gameplay;
    if (controls.GetState().Value is not { ObservedRunId: not null, Paused: false } state) return;
    var queued = controls.Request(GameplayControlAction.Pause, state, allowExperimental: true);
    if (queued.Success) pending = queued.Value;
    else ctx.Log.Log(LogLevel.Warning, queued.Error!.Message);
}
```

原样传入刚读到的快照。`Request` 成功表示请求已排队，宿主会在命令阶段再次检查局次、控制器和游戏状态。执行结束自动释放本次控制权。`allowExperimental` 需要显式开启，具体动作仍取决于原版支持。

在后续帧读 `pending.Snapshot`，也可以异步等待 `pending.Completion`。检查返回记录的 `State`、`Error` 和 `Receipt`。取消、拒绝和结果未知都会返回记录。不要在游戏线程同步等待，也不要在异步回调中直接访问游戏。重试是否进入新局要看后续开局事件。完整示例见 [PlayKeys](samples/PlayKeys/Plugin.cs)。

### 常用入口

| 需求 | 入口 |
| --- | --- |
| 场景、单局、生命周期 | `ctx.Game`、`ctx.Run`、`ctx.Lifecycle` |
| 曲库、选曲、查分 | `ctx.Songs`、`ctx.Selection`、`ctx.Scores` |
| 原版控制、时钟、判定 | `ctx.Gameplay`、`ctx.Clock`、`ctx.Judgements` |
| 原版界面、导航、输入 | `ctx.UI`、`ctx.Navigation`、`ctx.Input` |
| 声音、视觉、相机、设置 | `ctx.Audio`、`ctx.Visuals`、`ctx.Camera`、`ctx.Settings` |
| 本地选曲和内容 | `ctx.LocalSongs`、`ctx.Content` |
| 存储、多语言、插件服务 | `ctx.Storage`、`ctx.Localization`、`ctx.Mods`、`ctx.InstalledMods` |
| 性能和原版调用 | `ctx.Diagnostics`、`ctx.Hooks` |

这些属性按需取得已有服务。先在清单声明所需能力，再调用对应属性。可选功能使用 `ctx.Optional<T>(id)` 判断 `Available`。场景或单局资源可登记到 `ctx.CreateScope("name", ScopeLifetime.Scene)` 或 `ScopeLifetime.Run`。插件级资源用 `ctx.Own(...)`。

## 在游玩和暂停时显示连击

在解压后的 Creator 根目录运行以下两条命令，创建一个可直接修改的 [LiveInfo](samples/LiveInfo/Plugin.cs) 项目并预览。预览会执行模组代码，请只运行可信项目。

```powershell
.\riz.cmd new HudDemo --template hud --id studio.live
.\riz.cmd dev HudDemo --offline --preview --once
```

每局依次打印游玩、暂停和继续后的文字。第一局的连击从 6 变为 9，暂停期间保持 6。第二局进入 Challenge，右侧计分栏留空。模板没有注册结算文字，因此两处结算均显示 `(empty)`。去掉 `--once` 即可边改边看。

每段文字后会列出位置、注册 ID、状态和「显示行数 / 请求行数」。例如 `GameplayHud/live Attached 2/3` 表示模组提交三行，当前能显示两行。返回 `null` 会标为 `Hidden`，格式无效会标为 `FormatFailed` 并给出错误码。预览复用 Player 的排版规则，实际位置和遮挡仍需进游戏查看。

在 `plugin.json` 中声明 `riz.ui.windows` 和 `riz.runs.read`。在 `OnEnable` 里注册一次。框架会在游玩时更新左侧文字，暂停时切换到曲师下方，继续或重试时撤掉旧文字。

```csharp
var live = ctx.UI.AddHudSection("combo", s =>
    s.Live is { } n ? $"Combo {n.Combo}" : null);
var pause = ctx.UI.AddPauseSection("combo", s =>
    s.Live is { } n ? $"最高连击 {n.MaxCombo}    Miss {n.Miss}" : null);
if (!live.Success) ctx.Log.Log(LogLevel.Warning, live.Error!.Message);
if (!pause.Success) ctx.Log.Log(LogLevel.Warning, pause.Error!.Message);
```

每处最多四行，所有模组共享。单次可返回一至三行纯文本，每行最多 44 个 UTF-16 代码单元。第一行放最重要的信息。回调共享本局快照，常规刷新间隔 250 毫秒。用 `null` 隐藏本次内容，停用时框架自动撤下文字。无法核对原版控件时查看日志。

LiveInfo 还会读取左右计分栏。时钟能力 `riz.gameplay.clock` 是可选项。仅在时钟对应本局且单位确认为秒时显示 `s`。暂停、离线预览或时钟不可用时，显示标记为 `Chart` 的谱面原始时间。

### 检查文字有没有显示

在主线程的诊断按钮回调里读取最近一次排版结果。以下代码沿用上面的 `combo`。同一个 ID 可以分属游玩 HUD 和暂停菜单，排查时要看 `Location`。

```csharp
var status = ctx.UI.ReadTextSections();
if (status.Success && status.Value is { } rows)
{
    foreach (var row in rows)
    {
        if (row.Id != "combo") continue;
        ctx.Log.Log(LogLevel.Info,
            $"{row.Location}  {row.State}  {row.AttachedLines}/{row.RequestedLines}  {row.FailureCode}");
    }
}
else ctx.Log.Log(LogLevel.Warning, status.Error!.Message);
```

例如，游玩时 `GameplayHud` 为 `Attached 1/1`，`PauseMenu` 为 `Waiting 0/0`。暂停后两处互换。若显示 `Attached 1/3`，表示三行中只排下第一行。看到 `Hidden` 时检查回调的返回条件，看到 `FormatFailed` 时检查异常和文本格式。

用 `ctx.Results.AddSection` 注册的摘要也会出现在同一份列表中。遇到 `OutOfSpace` 时试着缩短摘要，尤其是本地谱结算页。请在格式化回调结束后再查，回调中读取会得到 `NotReady`。默认只能查看自己注册的项目。开发模式下可以用 F10 的「界面」页对照各模组的行数和状态。

## 观察原版方法

13 个示例的入口都继承 `RizMod`。模组 ID、依赖、冲突和能力只写进各自的 `plugin.json`。复用已接收 `IPluginContext` 的组件时，可传入 `ctx.Scope`，它会沿用当前模组的注册和清理范围。

只读取实时分数时声明 `riz.runs.read`，用 `ctx.LiveRun.GetSnapshot()`。需要观察原版调用时声明 `riz.hooks.observe`。例如，在 `OnEnable(ModContext ctx)` 里加上这几行即可记录原版重试方法的返回。

```csharp
var retry = ctx.Hooks.Subscribe(GameHookPoints.Retry, HookPhase.After, call =>
    ctx.Log.Log(LogLevel.Info, $"Retry #{call.Invocation}"));
if (!retry.Success)
    ctx.Log.Log(LogLevel.Warning, retry.Error!.Message);
```

查看 [HookMonitor](samples/HookMonitor/Plugin.cs) 了解如何按同一方法的调用编号配对、按局次统计判定，以及在一个回调不可用时继续观察其他方法。`After` 只说明方法返回，实际重试请核对局次变化。订阅在模组停用时自动释放。

## 先查 SDK 能力

先在 Creator 根目录查一次所需能力，命令不读取游戏进程。

```powershell
.\riz.cmd doctor --capability riz.gameplay.controls
```

结果包括 `ctx.Gameplay`、适用场景、成绩影响和恢复方法。声明 `requiredCapabilities` 后可以直接读对应属性。可选功能使用 `ctx.Optional<T>(id)` 并检查返回值。使用 `SdkCapabilityGuide.Find(id)` 可以得到同一份说明，查询不会启动游戏模块。

打开 [sdk/API.md](sdk/API.md) 查看各项能力的用途、使用条件、C# 服务查询示例和接口成员。机器可读索引在 `sdk/sdk-contracts.json`。以下命令需要 PowerShell 7.2 或更高版本，无需启动游戏。

```powershell
$r = ./Get-RizCapabilities.ps1 -SdkDirectory ./sdk -PluginManifest ./samples/LiveInfo/plugin.json
$r.plugin.sdkInRange
$r.plugin.required | Format-Table id, state, usage
$r.capabilities | Where-Object area -eq '设置' | Format-List id, example, limit, members
```

`Declared` 表示引用包声明了该服务，`Reserved` 表示仅预留 ID，`Missing` 表示 SDK 未声明。用 `-Json` 可导出结果。实际能否使用取决于游戏版本、当前场景和宿主状态，需在运行时检查返回值。

## 让玩家选择本地 ZIP

在 `plugin.json` 声明 `riz.packages.catalog`，通过 `ctx.Packages` 使用目录服务。参考[获取模组](samples/ModManager/Packages.cs)的 `OpenPackages` 和 `ConfirmRequest`。首次查询会创建 `BepInEx/RizToolbox/Inbox`，初始列表只含文件名、大小和修改时间。当前实现只读取本机文件，不下载或执行插件。

| 调用 | 回执 |
| --- | --- |
| `QueryAsync(scope.Lifetime)` | 收件箱、已登记的外部模组、待办和跳过的异常条目数量 |
| `RequestAsync(PackageChange.Import, file, cancellation: scope.Lifetime)` | 选中 ZIP 的摘要和待办编号 |
| `RequestAsync(PackageChange.Update, file, installed, scope.Lifetime)` | 目标模组当前版本、归属记录摘要和更新包摘要 |
| `RequestAsync(PackageChange.Remove, null, installed, scope.Lifetime)` | 申请卸载已登记的外部模组 |
| `WithdrawAsync(request, scope.Lifetime)` | 撤销本模组提交的待办 |

在主线程发起操作。保存任务，在帧回调中检查 `IsCompleted` 后再读回执，避免阻塞游戏。文件读取和摘要计算在后台执行。服务每个作用域同时接受一个操作。场景结束时取消未提交的工作，已写入的待办会保留。每个 ZIP 最大 64 MiB，最多显示 256 个文件、512 个模组归属记录和 32 条待办。

让玩家先用原版确认框选择文件。成功回执只表示已提交待办，退出游戏后仍需使用 Player 的「待办」复核。安装器会重新读取 ZIP、核对摘要、模组版本、依赖与文件归属。将模组更新交给玩家时，保留 `plugin.json` 的 ID 并提高版本号。退出游戏后，玩家也可直接在「导入 ZIP」选择新版。Player 只更新它曾导入且文件完整的模组，保留玩家原有启停选择。单曲同名保留，主题同 ID 拒绝覆盖。外部安装器的 `IPackageInstaller` 分离目录查询、检查、确认执行和撤销。游戏内模组拿不到文件替换接口。

## 打开开发面板

先安装同一次构建的 Player，退出游戏，在解压的 Creator 目录运行下面两行。游戏路径可从 Steam 的「浏览本地文件」复制。请使用可信的 Creator 目录，命令会编译其中的 `samples/DeveloperPanel`。

```powershell
$env:RIZ_GAME = 'D:\SteamLibrary\steamapps\common\Rizline'
.\riz.cmd dev --panel on
```

从 Steam 启动后按 **F10**，或进入主菜单、选曲页的设置并点「开发」。若其他模组已占用 F10，使用设置入口。面板随场景重建，按 F10 或点「收起」即可关闭窗口。

| 页面 | 能看到什么 |
| --- | --- |
| 会话 | 最近一次宿主采集的场景、局次、谱面、暂停状态和原版对象观测 |
| 模组 | 每页一个模组，显示状态、作用域、资源、服务、异常和重启提示。在主菜单或选曲页可申请启停和重载 |
| 能力、适配 | 「能力」页点「详情」，逐项查看 SDK 入口、场景、成绩影响、恢复方法和当前可用状态。点「列表」返回。「适配」页显示验证状态与探测次数 |
| 界面 | 原版菜单按钮的状态和归属、当前挂点、快捷键、焦点和已登记的语义对象。点「层级」逐层查看原版控件 |
| 事件 | 最近的场景和游玩事件。仅在查看此页时订阅可用的判定、暂停、继续、重试、暂停菜单返回和跳过回调，保留最近 32 条。判定的 raw 为回调原始值 |
| 性能 | 最近采样窗口中各回调的 P95、P99 和峰值。游戏整帧和 GPU 耗时需另测 |
| 依赖 | 从「模组」页选中一项后查看它的[依赖、冲突及停用影响](#查看模组依赖与冲突) |
| 效果 | 查看当前局次、未关联和丢弃计数、仍生效的修改。可翻页查看最近 32 条记录，最新的排在最前。点「查看音量」[核对各模组的音量覆盖](#查看原版音量和覆盖来源) |

面板复用宿主发布的状态。「依赖」页按需读取宿主登记的模组清单，「效果」页按需读取已有的修改审计。三项操作都不会搜索游戏对象。SDK 模组可将 `riz.developer.inspect` 声明为可选能力，用 `ctx.Optional<IDeveloperDiagnosticsService>(DeveloperCapabilityIds.Inspect)` 检查后再调用 `Read()`。只有有效的 Developer 模式且关闭验证插件时才会提供服务。第一份快照发布前返回 `NotReady`。

退出游戏后运行 `.\riz.cmd dev --panel off`，撤出面板并恢复开启前的运行配置。原本已使用 Developer 的环境仍为 Developer。其他模组的开关保持当前选择。已有同名模组、无效配置、验证插件已启用或文件被外部改动时，命令会保留原文件并提示冲突。保管好 `.riz-toolbox/developer.json`，这是该安装的恢复记录。

### 查看原版音量和覆盖来源

在 F10 的「效果」页点「查看音量」。四项读数沿用游戏的原始数值，分别对应总音量、音乐、打击音效和界面音效。每次进入或点「刷新」时读取一次。翻页不会自动重读，返回审计、关闭面板或切换场景会清空这次读数。

| 字段 | 含义 |
| --- | --- |
| 当前 | 游戏实际返回的值。玩家刚调整音量时，它可能与「生效」不同 |
| 基线 | 覆盖开始前或之后由协调器接纳的原值。没有模组持有时，显示当前值 |
| 生效 | 最近一次成功协调的值。同一优先级下，后来登记的模组胜出 |

例如，基线是 0.8，两个模组分别请求了 0.3 和 0.6。若请求 0.6 的优先级较高，面板会标出它的名称和优先级。即使两者请求相同数值，面板也按登记记录标注归属。无法确认恢复结果时，基线和生效显示「—」，仍可看到游戏当前值。

Creator 面板可选请求 `riz.settings.read`，不请求 `riz.settings.override`。读数不依赖设置界面，不查找滑块，也不会重放覆盖。自制诊断模组可以把 `riz.developer.inspect` 和 `riz.settings.read` 加入 `optionalCapabilities`，在主线程调用 `ctx.Developer.ReadVolumes()`。服务尚未就绪时会返回 `NotReady`，请稍后刷新。

### 从自己的模组打开诊断页

在 `plugin.json` 的 `optionalCapabilities` 中加入 `riz.services`。以下代码适合放在调试按钮的点击回调里。当开发面板未安装或已停用时，隐藏该按钮即可。普通玩家无需安装 Creator。

```csharp
var services = ctx.Optional<IPluginServices>(InterPluginCapabilityIds.Services).Service;
var view = services?.Lookup<IPluginDataService>(
    new("riz.developer-panel.navigation", new(1, 0), new(2, 0)));
if (view is { Available: true, Descriptor.ProviderId: "riz.developer-panel", Service: { } panel })
{
    var reply = panel.Invoke(new("show", new Dictionary<string, string> { ["page"] = "events" }));
    if (!reply.Success) ctx.Log.Log(LogLevel.Warning, reply.Error!.Message);
}
```

可用页面依次为 `session`、`mods`、`capabilities`、`modules`、`ui`、`events`、`performance`、`dependencies`、`modifications`。也可用 `volumes` 直接打开「效果」下的音量页。页面就绪时 `Fields["volumeCount"]` 是本次显示的音量条数，读取失败时为 `0`。导航服务不返回音量值。再次打开同一页不会自动刷新。

`show` 受理后通常返回 `pending`。在后续帧中调用 `panel.Invoke(new("status"))`，当 `Value.Value` 为 `ready` 且 `Value.Fields["page"]` 对应目标页时，面板已完成该页的控件更新。等待时请设置超时。面板停用后丢弃旧引用，重新查询服务。发送 `close` 可收起面板，状态变为 `closed`。确认操作或文本输入期间切页会返回 `Conflict`。导航服务仅控制页面显示，启停和重载仍由用户在原版弹窗中确认。

### 查看模组依赖与冲突

1. 按 F10 打开「模组」，翻到要检查的模组，再点「依赖」。最上面列出停用它时受影响的运行中模组，包含间接依赖。
2. 看清声明方向。「必需」和「可选」是当前模组需要的服务方。「依赖本模组」和「可选使用本模组」来自其他模组。缺少可选项不影响基础功能。「排在它之后」只规定加载顺序。
3. 「对方声明冲突」也会阻止双方同时启用。最小版本包含在内，最大版本不包含在内。安装版本未命中范围时，不会仅凭这条冲突规则拦截启用。
4. 点「刷新」重新查询，或点「回到模组」返回刚才选中的条目。检查依赖不会启停模组，也不会读取模组文件。

自制诊断工具可以在主线程调用 `ctx.Developer.ReadRelations(modId)`。`Rules` 中的 `OwnerId` 是声明方，版本条件约束 `TargetId`。没有安装目标时 `TargetVersion` 为空。`MatchesVersion` 为空表示目标缺失或仅有加载顺序。`ActiveDependents` 按宿主的停用顺序排列，只列出通过必需依赖关联的运行中模组。这里显示的是一次查询的结果，实际启停仍由宿主核对当前实例。

### 为什么注册成功却看不到按钮

打开 **F10 → 界面**，找到按钮标题和对应的模组 ID。「不在目标场景」表示要先进入相应页面。「等待加载」时框架会自动重试。「当前场景不可用」时请核对错误码和游戏构建。「已挂载」表示控件已接入，还需打开对应页面才能看到它。

普通模组在主线程调用 `ctx.Menu.ReadButtons()` 即可查看自己的注册情况。需要声明 `riz.ui.windows`。每行的 `Id` 是注册时使用的局部标识，配合 `PluginId` 确定归属。

```csharp
var status = ctx.Menu.ReadButtons();
if (status.Success && status.Value is { } buttons)
    foreach (var button in buttons)
        ctx.Log.Log(LogLevel.Info, $"{button.Title}  {button.State}  {button.FailureCode}");
```

返回的是最近一次界面更新的快照，不会额外遍历 Unity 控件。按钮重新挂载或模组停用后，请重新读取。开发面板声明 `riz.developer.inspect` 后使用 `includeOtherMods: true` 查看全部模组。

### 查看原版控件

1. 在主菜单、选曲页、普通游玩或结算时打开 **F10 → 界面 → 层级**。面板列出当前场景已适配的原版画布。
2. 用「上一个」「下一个」移动选中行，点「进入」查看子项。每页最多八项，越过页尾会自动翻页。选中没有子项的控件时，可点「刷新」重读当前页。
3. 点「上一级」返回，或点顶部「界面」退出层级查看。切换场景后面板丢弃之前的路径。提示控件已改变时，点「重读」。

例如，在选曲页依次进入 `Canvas → Content → Card` 即可查看曲卡。游玩中的两个 `Canvas` 分别属于游玩和暂停，按顺序显示。每行列出控件类别、当前状态、子项数和对象名。隐藏的父级会使子项也显示为隐藏。停在同一页时显示上次读取的快照。整个操作不会点击原版按钮，也不会读取玩家填写的文字。

### 在 F10 面板重载自己的模组

首次部署请用 `riz install`。项目的 `plugin.json` 需在首次安装前就有 `"reloadable": true`，安装目录名应与 ID 一致，目录里只有这份清单和一个不超过 32 MiB 的托管 DLL。请给开发副本分配独立 ID。Player 自带模组、开发面板和通过安装器导入的 ZIP 请使用各自的更新入口。

1. 在主菜单或选曲页按 F10，打开「模组」，用上一页、下一页找到目标，点「停用」并确认。
2. 修改代码，在 Creator 目录执行 `.\riz.cmd dev .\MyMod --stage --game "游戏目录"`。命令编译一次，将旧 DLL 备份到 `BepInEx/RizToolbox/creator-backups/<模组 ID>/`，替换磁盘文件，打印新文件的 SHA-256。当前实例保持停用。
3. 等待宿主下一次文件检查，通常约 5 秒。点「重载 DLL」，核对原版弹窗中的 ID 和指纹前 16 位，确认后再点「启用」。加载会执行新代码，只确认自己信任的构建。
4. 取消会保留内存中的旧实例，磁盘上仍是新文件。要回退，请在退出游戏后将备份复制回原 DLL 的位置，再启动游戏。更改清单、资源或依赖后请重新安装并重启。

若想保存源码后自动编译并重载，可以直接运行 `.\riz.cmd dev .\MyMod --game "游戏目录"`。两种方式选一种即可。

编写自己的开发工具时，可以在主线程读取 `ctx.InstalledMods.Read()`，将选中的当前实例传给 `RequestReloadAsync`。需要 `riz.mods.installed`、`riz.developer.inspect`、`riz.scenes` 和 `riz.ui.windows`。异步等待回执，成功后用 `Current` 取得新实例，用 `Sha256` 取得已加载文件的完整指纹。切换场景、目标状态变化或请求方停用都会阻止这次替换。

## 离线调试 BepInEx 插件

在 Windows x64 上使用 BepInEx 6 IL2CPP `6.0.0-be.789` 的解压目录。下面的命令在 Creator 根目录运行，`$bep` 下应有 `core\BepInEx.Core.dll`。插件项目放在空目录。请只编译、运行可信项目，单独的进程仍有当前用户的文件和网络权限。

```powershell
$bep = 'D:\Tools\be.789\BepInEx'
.\riz.cmd new .\Signal --template be789 --id studio.signal
.\riz.cmd check .\Signal --from $bep
.\riz.cmd dev .\Signal --offline --from $bep
```

第一次编译时，Creator 会从随包目录读取 RizToolbox SDK 并核对文件指纹。若本机缺少 .NET 6 目标引用包，.NET SDK 会通过 NuGet 下载。`--offline` 指模拟游玩事件，无需启动游戏。

打开 `Signal\Plugin.cs` 写事件处理。首次运行应该看到 `My observer started offline-1`、`My observer finished offline-1: 400000` 和第二局的对应记录。每次 `dev` 启动独立进程，由 be.789 加载作者的 `BasePlugin` 和随包的 Settings、Sessions、Summary。两个模拟局次共用 SDK 的场景、开局和结算事件。命令不会启动游戏，也不会扫描 `$bep\plugins` 或读取那里的配置。

- 在 `plugin.json` 编辑 ID、版本和依赖。Creator 生成 `BepInPlugin` 和 `BepInDependency`，无需在代码重复填写。离线进程可依赖三个随包观察插件。
- 配置保存在 `Signal\obj\riz-be789\config\studio.signal.cfg`。将 `ShowRunId` 改成 `false` 再运行，开局消息将隐藏局次编号。只有成功的会话才会保存配置。
- `check` 核对项目声明，加 `--from` 时校验 be.789 文件。`build` 会编译并检查组件。`pack` 收录插件 DLL、清单和明确声明的私有库。同名归档会被保留。请更换版本号或输出目录后重试。
- 若插件回调抛错，其他观察者仍可收到事件。命令最终返回失败，控制台会标出异常。

### 读取另一个观察插件的设置

在 `Signal/plugin.json` 的 `dependencies` 数组里加入 `"riz.observer.settings"`。在 `Plugin.Load()` 里就能读取 be.789 已经加载的同一个设置实例。

```csharp
var settings = RizObservers.Settings;
RizEvents.Report($"Typed ShowScore={settings.ShowScore}");
```

再运行 `.\riz.cmd dev .\Signal --offline --from $bep`。首次使用默认配置时，输出应包含一次 `Typed ShowScore=False`。示例读取设置开关，不会修改它。

Creator 在编译时按清单生成 `RizObservers`。可以直接依赖的三个插件为 `riz.observer.settings`、`riz.observer.sessions`、`riz.observer.summary`，对应属性为 `Settings`、`Sessions`、`Summary`。只声明 Summary 时不会生成 `RizObservers.Settings`。请在 `Load()` 或之后的回调中使用这些属性。随包观察插件的 DLL 由离线宿主提供，不打入作者的 ZIP。此功能仅适用于 Creator 的 be.789 离线会话。旧预览工程请使用新版 `riz new` 生成的 `.csproj`，其中包含按依赖启用的程序集引用。

### 同时验证一个 SDK 模组

```powershell
.\riz.cmd new .\Companion --template mod --id studio.companion
.\riz.cmd dev .\Signal --offline --from $bep --with .\Companion
.\riz.cmd build .\Signal --from $bep
.\riz.cmd pack .\Signal --from $bep --output .\out
```

`--with` 编译指定的独立 SDK 项目，通过正式加载器和 PluginHost 启停。快照支持 `ctx.Game`、`ctx.Run` 和 `ctx.LiveRun`。通过 `ctx.Events` 订阅 `RunStarted` 与 `RunFinished`，可以与观察插件的同一局次记录对照。UI、输入和 Unity 对象需要真实游戏。普通 SDK 项目加上 `--preview` 即可预览[游玩和暂停文字](#在游玩和暂停时显示连击)及[结算文字](#预览两次结算)，无需 BepInEx。

### 试跑收到的插件 ZIP

如果拿到的是上一步生成的 `studio.signal-1.0.0-be789.zip`，可以直接核对和试跑。无需解压，也无需原工程。先指定 be.789 所在目录。

```powershell
$bep = 'D:\Tools\be.789\BepInEx'
$zip = '.\out\studio.signal-1.0.0-be789.zip'
.\riz.cmd doctor --package $zip --from $bep
```

检查会核对清单、入口 DLL、随包依赖和私有库，列出 ZIP 及各文件的 SHA-256。加 `--json` 可读取 `entryAssembly`、`dependencies` 和 `requiresNativeConsent`。不加 `--from` 时按普通 Player 包检查，开发包会被拒绝。

确认来源可信、指纹与作者提供的一致后再运行。检查通过只说明格式与依赖匹配。插件运行时拥有当前用户的权限。

```powershell
.\riz.cmd dev $zip --offline --from $bep
```

看到 `Completed 2 synthetic runs.` 表示完成两局模拟。加 `--with .\Companion` 可同时编译并运行自己的 SDK 项目。若包中声明了原生库，每次试跑都要额外加 `--allow-native`。ZIP 试跑使用临时配置，结束后清理。需要反复修改配置时请改用源码项目。

`*-be789.zip` 仅供开发验证。普通 Player 不会导入该归档。第三方 BepInEx 插件、原生库和 Unity 绑定仍未在 Player 开放。验证随包观察插件的实际游戏回调请看[只读示例](#bepinex-只读示例)。

### 用游戏记录回放一次重试

如果问题只在某一局发生，可以把这次游玩的场景、开局和结算事件交给模组重放。无需再次启动游戏。请保留本次 `BepInEx\RizToolbox\diagnostics` 下的会话目录，里面有 `session.json` 和以 `events-000001.jsonl` 开头的一组日志。等游戏退出后再读取。

在 Creator 目录中将 `$session` 换成这次会话的完整路径，先用第一篇教程里的 TimingDemo 查看结算文字。

```powershell
$session = 'D:\Rizline\BepInEx\RizToolbox\diagnostics\会话目录名'
.\riz.cmd dev .\TimingDemo --offline --preview --once --replay $session
```

检查两个模组是否收到同一局的事件，可以加 `--with`。下面使用上文的 be.789 开发包与 SDK 项目。也可以把 ZIP 路径改成源码项目目录。

```powershell
.\riz.cmd dev .\out\studio.signal-1.0.0-be789.zip --offline --from $bep --with .\Companion --replay $session
```

重试后看新一局的 `RunId`。已关联的开局和结算使用同一编号，不同局使用不同编号。末尾的 `Replayed 10 events, 2 starts and 2 results.` 表示回放了 10 个事件，其中有两次开局和两次结算。缺少结算时只发出已记录的事件。没有 Fast/Late 的记录仍显示缺少数据。

回放按记录顺序执行，适用于排查回调、局次关联和结算格式。它跳过没有记录的操作，不还原逐帧速度、暂停按钮、音符或 Unity 界面。当前读取 0.4.0 / Steam 27110683 的诊断格式，最多四个事件文件，每个不超过 1 MiB。缺少开头、跨会话混用、场景跳号、末行写入不完整或结算记录矛盾时会报错。请只在本机对可信模组使用，公开反馈时避免上传整份个人日志。

### 边玩边查看回调

进入游戏主菜单后，在 Creator 目录打开终端。把 `$game` 改成包含 `Rizline.exe` 的目录，启动已创建的 TimingDemo。

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Rizline'
.\riz.cmd dev .\TimingDemo --follow $game
```

看到 `Loaded SDK mod` 后开始游玩。结算时终端会分别预览原版结算区域和本地结算摘要的文字。收到完整的判定统计才显示 Fast 和 Late。游戏窗口中的显示保持原样。

要核对重试前后的局次编号，可同时观察 be.789 插件和独立 SDK 模组。沿用上文的 `$zip` 和 `$bep`，也可以将 `$zip` 改成观察插件项目目录。

```powershell
.\riz.cmd dev $zip --follow $game --from $bep --with .\Companion
```

- 支持 Standard 和 Developer。Creator 从本次启动的日志开头读起，随后只处理追加的完整行。每次重试观察新的开局编号。写入或刷新日志可能略有延迟。
- 关闭游戏后，终端会读完最后一批事件并退出。也可以按 Ctrl+C 停止观察。启动另一场游戏后要重新运行命令。会话已结束时用上面的 `--replay`。
- 观察只转发场景、开局和结算。不会安装模组、启动游戏、切换 Player 模式或把第三方 DLL 载入游戏。只运行可信项目。声明原生库的插件仍需为本次运行指定 `--allow-native`。
- 日志轮换已删除开头时，请在下一次启动后尽早连接。若发现跨会话的记录或缺失的场景，观察会停止，已送达的回调无法撤销。

### 调用自己的 C++ 库

这个例子在两次模拟结算中计算离 750,000 分还差多少分。C# 读取结算事件，把两个整数交给 C++，只记录计算结果。需要 Windows x64、Visual Studio 的 C++ x64 工具和上文的 `$bep`。在 **x64 Developer PowerShell** 中进入 Creator 根目录，阅读生成的源码后再编译。

```powershell
.\riz.cmd new .\ScoreGoal --template be789-native --id studio.goal
.\ScoreGoal\Build-Native.ps1
.\riz.cmd check .\ScoreGoal --from $bep
.\riz.cmd dev .\ScoreGoal --offline --from $bep --allow-native
.\riz.cmd pack .\ScoreGoal --from $bep --output .\out
```

首局 400,000 分，日志会显示 `Points to goal for offline-1: 350000`。次局 800,000 分，对应 `offline-2: 0`。可以在 `dev` 命令末尾加 `--with .\Companion`，对照 SDK 模组收到的同一局成绩。

- 模板中的 `Build-Native.ps1` 只编译示例的 `RizScore.cpp`，并把 `RizScore.dll` 的 SHA-256 写入 `plugin.json`。修改 C++ 后要重新运行脚本，再启动新的开发进程。
- 自己的库放在项目目录的 `native/win-x64` 下。把每个 DLL 的文件名和摘要写入 `nativeDependencies`，例如 `[{ "file": "RizScore.dll", "sha256": "填写 64 位十六进制摘要" }]`。可用 `(Get-FileHash .\native\win-x64\RizScore.dll).Hash` 查看摘要。
- 每个项目最多 8 个带导出函数的原生 x64 DLL，每个不超过 16 MiB。使用独立文件名，避免与系统 DLL 同名。每个库通过 `[DllImport("RizScore.dll", ExactSpelling = true)]` 这样的直接声明使用。声明和编译结果必须一致。请把额外的第三方依赖静态链接到自己的 DLL。
- `check` 只校验清单和文件。`build`、`pack` 会调用项目构建脚本。在 `dev --offline` 中，每次都要显式传入 `--allow-native`。子进程重新校验文件，首次调用才载入，退出时结束本次会话。该选项不写入玩家配置。
- **只编译和运行可信源码**。文件摘要用于核对版本。子进程拥有当前用户的系统权限，原生代码故障可能终止整个调试会话。示例采用 `scorePolicy: isolated` 和 `reloadable: false`，不访问游戏成绩。Player 的「导入 ZIP」会拒绝这种开发包。

## BepInEx 只读示例

这三个示例用于验证同一个启动入口下的配置、依赖和游戏事件。仅适用于 Windows x64、Steam 27110683 和 BepInEx 6 IL2CPP `6.0.0-be.789`。普通 SDK 开发与游玩无需这项功能。

先退出游戏，按上节启用开发面板。如果曾从 be.789 迁移，工具会查找原来的 `BepInEx/core`。全新安装可以用 `--from` 指向另一份已解压的 `BepInEx` 目录，无需把启动文件复制到游戏里。两种方式任选一种。

```powershell
.\riz.cmd dev --bepinex on
.\riz.cmd dev --bepinex on --from 'D:\Tools\be.789\BepInEx'
```

下次启动后，按 F10 打开「模组」查看状态。在 `BepInEx/RizToolbox/toolbox.log` 中搜索 `[be.789]`。如果调整过日志级别，设为 `Info` 才会显示观察记录。

| 项目 | 观察内容 |
| --- | --- |
| `Settings` | 通过 BepInEx 配置服务读取 `Report.ShowScore`，默认关闭 |
| `Sessions` | 订阅场景变更和开局事件，记录场景代次及局次编号 |
| `Summary` | 声明对 Settings 的依赖，只为已关联到开局的结算按配置记录分数 |

要在本地日志中显示分数，请退出游戏，打开 `BepInEx/RizToolbox/observers-be789/config/riz.observer.settings.cfg`，在 `[Report]` 段设置 `ShowScore = true`，再重新启动。

`advanced/be789` 里有对应的三个项目和编译引用。下面命令会同时构建 Summary 所依赖的 Settings。编译使用解压后的官方 `core` 目录和本包的 SDK。

```powershell
$core = 'D:\Tools\be.789\BepInEx\core'
dotnet build advanced/be789/Sessions -c Release "-p:BepCore=$core"
dotnet build advanced/be789/Summary -c Release "-p:BepCore=$core"
```

当前 Player 只加载随该版本编译的三个示例。自行编译的 DLL 仅供学习和离线开发。未经验证的第三方插件、游戏类型绑定及原生库仍未开放。请保留 `.riz-toolbox/observers-be789.json`。有额外文件、DLL 被修改或记录版本不符时，本次运行会跳过观察插件。

退出游戏后运行 `.\riz.cmd dev --bepinex off` 可单独移除观察组件。关闭开发面板、卸载 Player 或更新到不同的启动器时也会移除。示例配置保留，升级后需要再次启用。

## 查看模组运行情况

在 Developer 模式下启动游戏，执行 `./Get-RizCapabilities.ps1 -GameDirectory $game -Overview`。用 `-Overview -Json` 可在输出的 `overview` 中取到当前场景、局次和原版对象观测、最近 16 条事件、模组错误、资源数和耗时。50 ms 以上的次数按会话累计，P95、P99 和峰值来自最近的采样窗口。

离线查看可传 `-StatusPath <运行期间保存的 status.json>`。能力历史只保留版本与支持状态。未启动的功能不会因查看而启用，缺少观测时请勿推断对象不存在。

### 查看单个模组需要什么

在作者包根目录运行，`$game` 指向装有框架的游戏目录。也可用 `-StatusPath` 指向保存的状态或能力快照，离线查看。

```powershell
$r = ./Get-RizCapabilities.ps1 -GameDirectory $game -PluginManifest ./samples/LiveInfo/plugin.json
$r.plugin | Format-List id,sdk,minSdk,maxSdkExclusive,sdkInRange
$r.plugin.required | Format-Table id,state,verification,reason
($r.plugin.required | Where-Object id -eq 'riz.runs.read').operations
```

`sdkInRange` 检查 SDK 版本。`Available` 表示采样时可用，`Dormant` 表示尚未被唤醒，`Waiting` 表示正在等游戏对象或依赖，`Unsupported` 表示当前适配不支持，`Missing` 表示快照里查不到该能力。脚本仅读取清单声明的必需能力，不加载 DLL。依赖、冲突和具体场景仍由宿主检查。

| 想实现的功能 | 先看哪个示例 | 注意事项 |
| --- | --- | --- |
| 显示局内信息 | [LiveInfo](samples/LiveInfo/Plugin.cs) | 用 `ctx.UI.AddHudSection` 和 `AddPauseSection` 显示原版统计，结算只记录匹配当前局次的最终成绩 |
| 统计判定和偏差 | [JudgementAnalysis](samples/JudgementAnalysis/Plugin.cs) | [回看上局判定](#回看上局判定)，区分原版结算和末次采样。有可换算为毫秒的偏差时才显示四档 |
| 观察原版方法 | [HookMonitor](samples/HookMonitor/Plugin.cs) | 按局次和调用标识配对。中途启用时只统计启用后的回调，旧局的迟到结算不会清空本局计数 |
| 查看会话、回调和耗时 | [DeveloperPanel](samples/DeveloperPanel/Plugin.cs) | 仅由 Creator 在开发模式安装，使用公开的只读诊断接口 |
| 在本地谱失误后暂停 | [Practice](samples/Practice/Plugin.cs) | 只对原版返回后确实增加的计数做反应。通过保护中的局次和控制权请求原版暂停 |
| 注册快捷键 | [PlayKeys](samples/PlayKeys/Plugin.cs) | 检查按键占用和当局状态。重试从原版暂停菜单发起 |
| 切窗后保持播放 | [BackgroundPlay](samples/BackgroundPlay/Plugin.cs) | 进入游玩后再切窗。手动暂停保留。单独安装，离开时漏键仍算 Miss |
| 在设置里管理模组 | [ModManager](samples/ModManager/Plugin.cs) | 复用设置栏与确认框，管理启停、开关和列表选项 |
| 在选曲页查分 | [SongScores](samples/SongScores/Plugin.cs) | 在原版设置中选择显示范围，点查分按钮时只读一次当前曲卡 |
| 查询歌曲和成绩 | [SongBrowser](samples/SongBrowser/Plugin.cs) | 只在当前曲包选中官方 EASY。确认卡片后再请求原版 Play |
| 从文件夹导入自制谱 | [LocalLibrary](samples/LocalLibrary/Plugin.cs) | 每首歌一个目录，进入主菜单或选曲页时刷新。由现有 LOCAL 浏览器选谱 |
| 修改界面颜色 | [Theme](samples/Theme/Plugin.cs) | 颜色随作用域释放。选曲和主题示例在构建作者包时会带上 Basic 实现源码 |

## 用 riz 创建、验证和部署

在解压后的 Creator 目录打开 PowerShell 7.2 或更高版本。下面的命令使用 Windows 自带的 `cmd` 入口和 Creator 附带的工具。将目录加入 PATH 后可直接输入 `riz`。首次还原 .NET 6 目标包时可能需要联网。

```powershell
.\riz.cmd doctor
.\riz.cmd new TimingDemo --template timing --id wiki.timing
.\riz.cmd check TimingDemo
.\riz.cmd build TimingDemo
.\riz.cmd pack TimingDemo --output .\packages
```

- `new` 省略 `--template` 会提供选择。除了 `timing`，还有监听原版场景的 `mod`、无需 C# 的 `song`、`theme` 和用代码注册内容的 `provider`。目标目录必须为空。
- `check` 检查清单、SDK 范围、项目名和能力声明。给出 `--game` 后还检查已安装的依赖和版本冲突。可选能力缺失会提示。实际场景能否使用由运行时决定。
- `build` 编译并检查产物的托管引用。对曲目和主题文件夹执行素材检查。只对可信项目执行编译和打包。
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

关闭游戏后安装到已部署同一版本 Player 的目录。首次安装不会覆盖已经存在的模组。玩家收到 ZIP 后无需安装 Creator。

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

## 只对本地游玩生效的操作

[Practice](samples/Practice/Plugin.cs) 展示如何在一次失误后请求原版暂停。它只引用 SDK，依赖 `riz.gameplay.judgements`、`riz.gameplay.controls` 和 `riz.mods.installed`。

1. 读取真实回调的 `OriginalReturned`、`RuntimeNote`、`CountersBefore` 和 `CountersAfter`。只记录关联音符的计数变化。不要在判定回调里执行游戏控制。
2. 在下一次帧事件读取 `ctx.Gameplay.GetState()`。`LocalAttempt` 只在宿主确认了本地曲目、当前控制器、谱面与独立结算保护时有值。核对 `SessionId`、`ObservedRunId` 和 `SceneGeneration`。缺失时不请求。
3. 将该快照原样传给 `ctx.Gameplay.Request`。它会绑定已观察到的本地局次，执行前重新核对保护和局次。只允许本地游玩的模组仍需先检查 `state.LocalAttempt`。显式使用 `Acquire` 和 `Submit` 时要自行填写 `RequiredLocalAttempt` 并释放租约。
4. 在后续帧读取 `command.Snapshot`，区分排队、执行、拒绝、已返回和结果不明。遇到未知结果时不要自动重发。模组停用时尚未执行的请求会取消，玩家仍可操作原版暂停菜单。
5. 确认回执属于自己、原版已经暂停且局次一致后，用 `AddPauseSection` 在原版暂停菜单补一行失误原因。示例把 `riz.ui.windows` 和 `riz.runs.read` 声明为可选能力。没有空位时保留原版暂停，继续、换曲或停用时撤回提示。

## 不写代码制作主题

```powershell
.\riz.cmd new mint-sky --template theme
.\riz.cmd check mint-sky
.\riz.cmd pack mint-sky --output .\packages
```

修改生成的 `theme.json` 后重新检查。保留 `schemaVersion`、`targetSteamBuildId` 和唯一的 `id`，把 `name` 改成显示名。`color` 接受 `#RRGGBB` 或 `#RRGGBBAA`，`menuButtons: true` 把它应用到已登记的原版菜单按钮。也可以用 `targets` 数组指定至多 16 个准确的 `game.ui/` 或 `game.menu/` 颜色键。省略颜色和对应目标则不改动颜色。

需要替换原版 UGUI 图片或字体时，可按以下结构编写。示例中的 `Background` 和 `Title` 仅说明格式，实际填写目标场景中已验证的游戏对象名称。

```json
{
  "schemaVersion": 1,
  "targetSteamBuildId": 27110683,
  "id": "sky",
  "name": "晴空",
  "priority": 10,
  "background": { "scene": "MainMenu", "name": "Background", "png": "sky.png" },
  "fonts": [{ "scene": "MainMenu", "name": "Title", "builtin": "Arial.ttf" }]
}
```

- PNG 与清单放在同一层，文件名使用小写字母、数字或短横线。单张最大 1 MiB、2048 × 2048，限非交错 RGB/RGBA 8 位。`sprites` 是与 `background` 同结构的数组，二者总计最多 8 个目标。只打包清单和被引用的图片。
- 字体只能引用原版可用的 `Arial.ttf` 或 `LegacyRuntime.ttf`。场景名与对象名区分大小写。缺失或同名冲突时不强行覆盖。优先级从 -1000 到 1000，离开场景或停用时交还原版资源。
- 用 Player 的「导入 ZIP」安装，或者退出游戏后执行 `.\riz.cmd install mint-sky --game "<游戏目录>"`。安装新主题会启用「自定义主题」。同名可共存，同 ID 不覆盖。在主菜单或选曲页的「设置 → 模组 → 本地内容 → 切换主题」选择已导入的项目。可在「已安装」停用「自定义主题」。

## 在原版设置中加一个菜单

在 `plugin.json` 声明 `riz.scenes` 和 `riz.ui.windows`。将这两行放进 `OnEnable`。玩家可以从主菜单或选曲页的「设置」打开原版提示框。入口注册失败时，`.OrThrow()` 会使本次启用失败并释放已登记的资源。

```csharp
ctx.Menu.AddSettingsButton("about", "关于模组", () =>
    ctx.Menu.ShowMessage(new("intro", "关于模组", "开局后开始记录判定。"))).OrThrow();
```

需要处理回答时，给 `ShowMessage` 传第二个参数，例如 `answer => Save(answer == UiChoiceAnswer.Confirm)`。框架在执行回调前释放提示框的 ID 和焦点。切换场景或停用模组会清理窗口，不会替玩家作答。需要主动关闭窗口或检查窗口状态时，使用 `ctx.UI.ShowChoice` 并保留它返回的句柄。

需要多个选项时，用原版菜单。按钮由框架随场景重建。

```csharp
ctx.Menu.AddSettingsButton("tools", "工具", () =>
{
    ctx.UI.ShowMenu(new("page", "工具", new[] { "曲目信息", "诊断" }), index =>
    {
        if (index is int value) ctx.Log.Log(LogLevel.Info, $"选中了第 {value + 1} 项");
    });
}).OrThrow();
```

菜单支持 1 至 4 个选项，按上下方向切换或用鼠标点选，再由原版确认键提交。取消返回 `null`，场景切换和停用不会产生玩家回答。上个弹窗仍在播放退出动画时，新请求可能返回 `Conflict`。完整示例用场景作用域等待动画结束，空闲时没有翻页监听。

玩家包使用的 [ModManager](samples/ModManager/Plugin.cs) 把每一行菜单文字和对应操作写在一起。按功能查看[已安装](samples/ModManager/Installed.cs)、[本地内容](samples/ModManager/LocalContent.cs)、[获取模组](samples/ModManager/Packages.cs)和[关于与诊断](samples/ModManager/Diagnostics.cs)。

管理其他托管模组还要声明 `riz.mods.installed`。用 `ctx.InstalledMods.Read()` 取出当前快照，再把其中的一项交给 `RequestActivationAsync(item, enable)`。宿主会显示带有请求方、目标和版本的原版确认框。请在后续帧读取已完成的任务，避免阻塞游戏线程。`Waiting` 表示启用请求已记录，缺少的依赖或能力就绪后才会运行。原版入口不可用时应报告失败。

后台播放示例单独使用 SDK 的 `IBackgroundPlayService`，不要求安装 PlayKeys。先在前台开局，再切出窗口。已失焦或已暂停时不会自动恢复。宿主为同一进程的多个模组共享一个窗口监听，最后一个模组停用后才释放。示例集含十三个 ZIP。开发面板使用上面的专用命令安装。其余示例可单独解压到 `BepInEx/RizToolbox/mods/`。请按需选择。

## 直接放入自制谱

已安装 0.4.0 后，退出游戏，把 `RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip` 解压到游戏根目录。已有同名曲包时请保留自己的文件。压缩包内含导入模组、LOCAL 浏览器和一首示例曲，不会修改启用列表。将 `$game` 设为游戏目录。启动游戏后在主菜单或选曲页停留，在作者包目录运行下面的命令，或在模组管理界面启用这两个模组。

```powershell
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'sample.local-library,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
```

确认两行 `Succeeded` 都是 `True`。如果第一项失败，第二项不会发送，先查看返回的 `Message`。从游戏主菜单点 **开始**，进入选曲页，在顶部曲包栏点 **本地谱**，选择 **Tide Signal** 和 **Easy**。普通 Runtime 和 Basic 可浏览、切换难度。

使用支持本地开局的 LOCAL 试玩包时，在原版曲卡上点 **PLAY**。准备期间重复点击只提交一次。请求发出前切换曲目或难度、退出本地谱、离开选曲页、撤回曲目或停用浏览器都会取消请求。看到「开局中…」后请等游戏切场。打完后确认可重试，取消可返回选曲页。

### 用自己的音乐制作三难度曲包

在 Creator 解压目录打开 PowerShell。准备好自己的音乐、曲绘和 Rizline 谱面。转换音频需要把 FFmpeg 的 `ffmpeg` 和 `ffprobe` 加入 PATH。成品交给玩家时只需发 ZIP。

```powershell
.\riz.cmd new my-song --template song --charts easy,hard,insane --audio "D:\Music\我的音乐.ogg"
```

打开 `my-song` 文件夹，按下表替换示例。三个难度起初是相同的示范谱，工具不会自动编谱。只做一个难度时可用 `--charts hard`，它会保留 HARD 的原版编号 1。

| 文件 | 用途 |
| --- | --- |
| `song.json` | 改写曲名、曲师、画师、主题色，以及每张谱的谱师、MaxHit 和 MaxScore。这两个数需要谱师填写 |
| `music.ogg` | 新建时复制进来的音频，保留原文件 |
| `cover.png` | 曲绘 |
| `easy.json`、`hard.json`、`insane.json` | 各难度的独立谱面 |

```powershell
.\riz.cmd check my-song
.\riz.cmd build my-song --output .\preview
.\riz.cmd pack my-song --output .\packs
```

`check` 报告各难度的 BPM、音符数、音频和资源开销。`build` 将玩家所需的文件写入 `preview\my-song`，可试听其中的 `song.wav`。`pack` 直接从源目录生成 `packs\my-song.zip`，可以跳过预览。目标已存在时另选输出目录。游戏关闭后可运行 `.\riz.cmd install my-song --game "D:\SteamLibrary\steamapps\common\Rizline" --keep-both`，或在 Player 里导入 ZIP。

**换音乐时**，目录中只留一份 `music.ogg`、`music.flac`、`music.mp3`、`music.wav` 或合规的 PCM16 `song.wav`。若有两份，使用 `--audio "完整文件路径"` 指定本次音频。曲包内只保留一份 `song.wav`，源文件不变。原样使用 `song.wav` 时无需 FFmpeg。`--mono` 会请求单声道转换。

### 检查和打包自己的曲目

解压作者包，在根目录打开 PowerShell 7.2 或更高版本，需要 .NET 8。下面的命令会创建可编辑的 `my-song` 文件夹。把曲名、作者、难度和计数填入 `song.json`，替换谱面、曲绘和音频。标题、曲师、画师和谱师支持中文。

```powershell
./New-RizSong.ps1 ./samples/LocalLibrary/Charts/tide-signal -Folder ./my-song
./New-RizSong.ps1 ./my-song
./New-RizSong.ps1 ./my-song -ArchivePath ./my-song.zip
```

不传输出参数时只检查。报告列出每个难度的 BPM、线数、音符数、作者填写的 MaxHit 和 MaxScore，以及音频时长、采样率和声道数。报告中的 `retainedBytes` 是曲库登记预算，`uploadBytes` 是选中这首歌后上传音频与曲绘的预算，两项都不代表整个游戏的内存占用。加 `-Json` 可给其他工具读取。工具与游戏内的导入模组共用曲包格式，并使用框架的谱面、PNG 和 WAV 读取代码。检查通过后，实际开局仍取决于当前游戏版本、场景和原版解析结果。

ZIP 从 `BepInEx/` 开始，只含这一首歌的清单、曲绘、音频和引用的谱面。接收方先安装 LOCAL Folders 示例。已有同名内容时，请保留原文件，用 `-Id my-song-2` 另存。也可以关掉游戏后直接部署到装有导入模组的游戏目录，省去压缩和解压。

```powershell
./New-RizSong.ps1 ./my-song -GameDirectory $game
```

部署前会估算整个文件夹曲库的资源数和登记占用。格式不合法的其他曲目列入 `warnings`。此估算不含其他模组和上一局仍然持有的资源。工具不会改动启用列表，也不会覆盖已有曲目或压缩包。

### 直接导入单曲 ZIP

作者包的 `New-RizSong.ps1` 也可以直接读取收到的曲包。先检查，再退出游戏并指定已安装 LOCAL 文件夹模组的游戏目录。无需把收到的 ZIP 解压到游戏目录。

```powershell
./New-RizSong.ps1 ./my-song.zip
./New-RizSong.ps1 ./my-song.zip -GameDirectory $game
```

如果已有同名曲目，默认保留旧曲目并停止。希望安装两份时，使用下面的命令。第一次重名会尝试 `my-song-2`，已占用则继续顺延。返回值的 `id` 和 `destination` 给出实际 ID 和安装位置。目录名按大小写不敏感处理，最长 64 个字符。也可以用 `-Id my-remix` 明确指定新 ID。

```powershell
./New-RizSong.ps1 ./my-song.zip -GameDirectory $game -KeepBoth
```

同名曲目在 LOCAL 列表中会带上方括号标记，例如 `[my-song]` 和 `[my-song-2]`。收藏按曲目分别保存，筛选后仍能看到标记，开局提示和独立结算也会标明选中的是哪一份。

支持本工具生成的单曲 ZIP、只有一个曲目文件夹的 ZIP，以及直接把 `song.json` 和资源放在压缩包根目录的 ZIP。后两种分别用文件夹名和 ZIP 文件名（不含扩展名）作为默认 ID。如果 `song.json` 在根目录，`my-song (1).zip` 会按 `my-song` 导入。下载时附加的括号数字与本地曲库的重名编号分开计算。要使用其他 ID，或文件名含中文时，可加 `-Id` 指定英文或数字开头的 ID。曲名和作者仍可用中文。

单个 ZIP 最大 64 MiB。只接受曲目清单、曲绘、WAV 和清单引用的谱面。曲库模组安装包、多首歌、额外文件、重复文件名、链接和损坏的内容会被拒绝。需要改动曲包时，先用 `-Folder ./my-remix` 生成一份独立副本，再对该目录使用 `-Audio` 等选项。

### 转换长音频

若已有合规的 `song.wav`，默认原样复制，无需 FFmpeg。指定 `-Audio` 时，需在 PATH 中提供 `ffmpeg` 和 `ffprobe`，支持本地 WAV、FLAC、MP3、OGG。

```powershell
./New-RizSong.ps1 ./my-song -Audio ./music.flac -ArchivePath ./my-song.zip
./New-RizSong.ps1 ./my-song -Audio ./music.ogg -Mono -Folder ./my-song-mono
```

转换时优先保留源采样率和声道数。若超出预算，工具会尝试较低的常用采样率，输出为 PCM16 WAV。显式加 `-Mono` 才会混为单声道。无法完整放入时会报错。采样率降低会影响高频细节，转换后请试听并检查谱面偏移。原音频保持不变。

### 文件和难度

也可以直接复制示例到下面的曲库目录，替换文件后重新进入选曲页。

```text
BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/
└─ tide-signal/
   ├─ song.json
   ├─ song.wav
   ├─ cover.png
   └─ chart.json
```

- `song.json` 填写曲名、曲师、画师、`#RRGGBB` 主题色和 `charts` 数组。每个难度一项，`id` 不重复，`file` 指向同目录的谱面 JSON。难度索引 `difficultyIndex` 为 0、1、2，`maxHit` 和 `maxScore` 使用谱面作者提供的值。
- 曲卡下方的难度名取自 `name`，例如 `"Hard"`。大字等级取自可选的 `level`，接受一至两位数字和可选的加号，例如 `"5"`、`"12+"`。未填时显示 `-`。如需指定定数，另填数字 `rating`，例如 `12.75`。
- 使用 PCM16 WAV（最多 32 MiB）、RGBA8 PNG（最多 16 MiB）和 Rizline v0 谱面（每份最多 4 MiB）。每个导入模组最多登记 32 项资源，合计保留预算为 64 MiB。音频和曲绘各算一项，每张谱面再算一项。
- 文件夹曲库使用 `wav.pcm16` 第 2 版。登记时扫描文件并保存摘要，音频按 2 KiB 计入登记预算。开局时重新核对文件，分块填充 Unity 的完整音频剪辑。重试复用同一份打开的文件，退出并完成清理后才能替换它。游戏中请勿修改曲包。
- 单曲音频与曲绘的上传预算共 64 MiB。44.1 kHz 双声道 PCM16 每秒 176,400 字节，小曲绘时约能放 190 秒。大曲绘会降低可用时长。直接调用 SDK 时，`wav.pcm16` 第 1 版仍在登记时解码，文件限 16 MiB。
- 进入主菜单或选曲页后，歌曲会逐首出现。导入时可以继续操作。开局会取消剩余导入，回到菜单后会重新检查文件名、长度和修改时间。若复制时保留了原时间且大小不变，可停用再启用导入模组。删除该曲的 `song.json` 即可让它在下次刷新时下架。
- 编写导入模组时可参考 [LocalLibrary](./samples/LocalLibrary/Plugin.cs)。在主线程提交 `ListAsync`、`ReadAsync` 和 `RegisterBatchAsync`，只在任务完成后处理结果。不要在游戏主线程阻塞等待。后台负责文件读取与校验，原版谱面解析和登记仍在主线程执行。
- 更新期间会同时保留新旧资源。若某首歌无法导入，在 `toolbox.log` 中搜索 `LOCAL rejected` 和文件夹名。检查格式或缩小资源后重新进入选曲页。

### 在自己的模组读取本地成绩

在 `plugin.json` 中声明 `riz.content.local.catalog` 和 `riz.services` 后，通过 `ctx.LocalCatalog.Read()` 获取曲目快照，在玩家选择难度后查询「本地谱入口」提供的服务。下面的方法在主线程调用。停用或重载后要重新解析服务。

```csharp
static string BestScore(ModContext ctx, LocalSongChartSnapshot chart)
{
    if (chart.ScoreKey is not { } key) return "未提供计分信息";
    var browser = ctx.Mods.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
    if (browser.Descriptor?.ProviderId != LocalSongBrowser.Provider || browser.Service is null)
        return "请启用本地谱入口";
    var score = browser.Service.ReadScore(key);
    if (!score.Success)
        return score.Error?.Code == ErrorCode.NotReady ? "正在读档" : "暂时无法读取成绩";
    if (score.Value is not { } record) return "还没有本地记录";
    string best = record.Best is { } clear ? $"最佳 {clear.Score}" : "尚未通关";
    return record.SessionOnly ? best + "（仅本次运行）" : best;
}
```

`record.Latest` 包含最近一次通关或失败的完整计数。`ScoreKey` 只用于匹配相同内容。主菜单和选曲页都能查看本地成绩。只有在选曲页才会显示「在选曲页定位」。玩家明确选择定位后，在弹窗释放焦点的下一帧调用 `browser.Service.ShowChart(song.Song, song.Revision, chart.Id)`。它只定位，不启动游戏。收到 `Conflict` 时等待其他弹窗关闭，收到 `TargetExpired` 时重新读取目录。可参考 [ModManager 的本地内容菜单](samples/ModManager/Plugin.cs)。

### 读取或操作自制谱结算

用 `RequestPlayWithResult()` 保存本局的结果句柄。在主线程调用 `Read()` 读取结果。需要响应玩家操作时，`RequestReturn()` 请求回到选曲页，`RequestRetry()` 返回新一局的句柄。两者都触发当前结算页的原版按钮。拿到结果时按钮可能还在入场动画中。收到可重试的 `NotReady` 时，等页面就绪再试。每局只接受一次操作，受理后请等场景切换。完整示例见[LOCAL 结算操作](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/docs/Audio-content.md#从-local-结算返回或重试)。

## 从游戏日志读取一局结果

在 Steam 27110683 的 0.4.0 主机上保持 Info 或 Debug 日志，在开局前启用 LiveInfo、HookMonitor 和 JudgementAnalysis，打开「记录偏差分布到日志」。正常游玩至结算。以下命令只读取本地日志，不向游戏发送指令。保存过完整日志时可用 `-LogPath ./toolbox.log` 替代 `-GameDirectory`。

```powershell
$r = ./Get-RizRunReport.ps1 -GameDirectory $game
$r.completed       # 原版是否判定通关
($r.timed -gt 0)   # 是否有可换算为毫秒的样本
./Get-RizRunReport.ps1 -GameDirectory $game -RunId $run -Json
```

默认检查最近一次启动中最后开局的官方谱。尚未结算或中途退出时会报错，可传入同一会话中已结束的局次 ID。需要保留从启动到结算的日志。工具会同时查看当前文件和三份轮转文件。

使用 LOCAL 试玩包时，可以读取本次启动以来已显示在原版结算页的本地成绩。保留 Info 日志即可，无需启用上述三个模组。

```powershell
./Get-RizRunReport.ps1 -GameDirectory $game -Local |
    Format-Table RunGeneration, @{n='Song';e={$_.Song.Id}}, ChartId, Score, Perfect, Bad, Miss, endReason
```

每次显示结算页各占一行。用 `localSessionId` 和 `RunGeneration` 一起定位。暂停后重试会跳过未结算的那一局，因此第 1 行和第 2 行可能对应第 1 局和第 3 局。工具会核对 `surface` 为 `LevelOverControl.SetDetails`，并确认 `windowId` 中的局次和场景句柄有效。`-Local -Json` 始终输出数组。尚未显示结算页的游玩不会出现在列表中。`-RunId`、`-RequireClear` 和 `-RequireKeys` 仅适用于官方谱。

官方谱报告中的字段含义如下。

- `chartIdSource` 标明谱面编号的来源。`Both` 表示两端一致，`RunStarted` 或 `RunFinished` 表示只有该端记录了编号。两端都缺少编号、编号冲突或局次无法对应时会报错，不会自动改查上一局。
- `completed`、`finalFast` 和 `finalLate` 取自原版结算。`sampledEarly` 和 `sampledLate` 取自末次有效采样。两组计数各自缺失时输出空值。
- `paired` 是配对的 GetJudge 调用次数。`associated` 是已关联音符的正常返回次数，等于可计时的 `timed`、单位未确认的 `uncalibrated`、非计时的 `nonTiming` 和无效的 `invalid` 之和。
- `absoluteMilliseconds` 按绝对值分为小于 30、30 到不足 60、60 到不足 90、90 及以上四组。`timed` 为 0 时该字段为 `null`，日志显示 `Absolute ms unavailable.`。Miss 不会补成 0 ms。
- `-RequireClear` 同时要求原版通关和至少一个可换算为毫秒的样本。只有 `RawGameUnits` 时请省略该参数，用 `completed` 查看通关状态。`-RequireKeys` 另外核对开局前的 PlayKeys 快捷键注册。注册日志不代表玩家按过该键。

### 排查 F6 和 F7

在 Info 或 Debug 日志下启用「游玩快捷键」，按一次 F6 或 F7。无需等到结算。回到 Creator 目录运行下列命令，可用于本地谱或官方谱。

```powershell
./Get-RizRunReport.ps1 -GameDirectory $game -PlayKeys
./Get-RizRunReport.ps1 -LogPath ./toolbox.log -PlayKeys -Json
./Get-RizRunReport.ps1 -LogDirectory ./logs -RetrySummary
```

只需玩家口头反馈时，可以让对方在本次启动的日志里搜索 `F7 诊断`，找到同一次启用、同一编号的几行记录。文字提示供人阅读，脚本仍按 `PlayKeys` 和 `PlayKeysRetry` 的请求标识关联。界面和音频恢复时间需另行观察。

要核对整次启动的 F7 记录，把本次启动的 `toolbox.log` 和已有的连续分卷 `toolbox.log.1` 至 `toolbox.log.3` 放到 `logs` 目录，执行第三条命令。也可以用 `-GameDirectory $game -RetrySummary` 直接读本机日志。摘要分别列出快捷键注册、按键记录、受理、派发和新局观察。注册成功且按键记录为 0 时，只能确认绑定成功。摘要保留最近一次按键和最近一次新局观察，两者可能来自不同的请求。加 `-Json` 可读取字段 `last`、`lastObservedMs` 和 `lastObservedSameChart`。

`-PlayKeys` 的每条已记录按键事件占一行。先看 `stage` 和 `reason`，再看执行状态。短时间内相同的忽略或拒绝记录可能被合并，不能据此统计按键次数。

| stage | 含义 |
| --- | --- |
| `ignored` | 模组未发出请求。`Pending` 表示上一条操作还没处理完，`Focus` 表示弹窗或文字输入占用了焦点，`NoRun` 表示尚未识别局次，`StateUnavailable` 表示暂时读不到游玩状态。 |
| `rejected` | 请求未被受理，查看 `error`。 |
| `accepted` | 已受理，当前日志没有匹配的回执。 |
| `completed` | 已收到同一请求的回执。用 `state` 区分执行成功、拒绝、取消和结果未知。 |

F7 的 `runId` 始终指按键时的局次。即使新局在回执之前开始，`state` 仍只描述原请求的处理结果。要核对换局，请查看同一行的五个字段。

| 字段 | 如何读 |
| --- | --- |
| `paused`、`levelOver` | 发起请求时，原版是否处于暂停、关卡是否已结束。 |
| `nextRunId` | 受理后，在同一会话首次观察到的新局次。没有观察到时留空。 |
| `nextRunMs` | 从模组请求重试到收到开局事件的毫秒数。无法据此确定第一帧画面或音频恢复时间。 |
| `sameChart` | 两个谱面 ID 一致为 `True`，不同为 `False`。本地谱按提供者、曲目和难度共同判断。任一 ID 缺失或格式不明时留空。 |

同一条 F7 记录中，`state=Succeeded`、`dispatched=True`、`paused=True` 和 `sameChart=True` 表示已派发暂停时的重试请求，且请求后观察到了同一张谱的新局次。新局通知可能先于回执到达。还要结合画面确认 HUD、音符和音频恢复。仅凭事件先后无法确定换局原因。结算页上的重试按钮也不会记成 F7。

模组最多观察 60 秒。下一次 F6 或 F7 被受理，或原请求收到拒绝、取消或结果未知的回执时，停止观察。已记录的事件保留。新按键被忽略或未获受理时，原观察继续。生命周期服务不可用、超时或会话已切换时，字段可能留空，表示证据不足。若输入系统在回调前拦截按键，这里不会出现事件。只有注册记录时无法判断按键是否到达模组。

## 预览两次结算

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

`(empty)` 表示该位置没有可显示的文字。例如，单行 37 个普通英文字母能放进普通结算，放不进本地谱结算。可根据各段的 `Hidden`、`FormatFailed` 或 `OutOfSpace` 排查原因。预览支持场景和局次快照、开局与结束事件、[游玩和暂停文字](#在游玩和暂停时显示连击)及 `ctx.Results.AddSection`。不模拟 Unity 画面、逐音符判定或真实输入。模拟成绩不会写入游戏。

## 一起预览两个模组

在同一个 Creator 目录下准备两个可信的 SDK 项目。若已按前文创建过 `HudDemo`，跳过第一条命令。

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

按[让玩家控制是否显示统计](#让玩家控制是否显示统计)修改 `TimingDemo` 后，在 Creator 目录运行以下命令。第一条按默认值显示两局结算，第二条模拟玩家在开局前关闭统计。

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

先按[打开开发面板](#打开开发面板)启用 Developer 模式。只使用命令行时，也可以在游戏关闭时将 `BepInEx/RizToolbox/runtime.json` 中的 `mode` 设为 `Developer` 并关闭 `enableProofPlugins`，再从 Steam 启动游戏。要自动应用修改，请在已设置 `RIZ_GAME` 的终端运行以下命令。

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

---

## 从 C# 发布 LOCAL 曲包

### 导入成品示例曲

如果想先看效果，可以在 GitHub Actions 的 Windows 构建页面下载 **`TideSignal-LOCAL-Mods.zip`**（里面自带示例曲 `demo.tide-signal` 和选曲窗口 `tools.local-catalog`）：

1. 关闭游戏，把压缩包里的两个文件夹解压到 `<游戏目录>/BepInEx/RizToolbox/mods/`。
2. 启动游戏，按下面的“启用并查看曲目”步骤启用 `demo.tide-signal` 和 `tools.local-catalog`。

> 目标为 Steam 27110683、框架 0.4.0 和 SDK 1.8.0。普通包支持注册、浏览与选谱。旧版引擎候选包有独立的版本限制，请勿混装。

### 用模板做自己的自制谱曲包

`riz-song` 模板自带一首示例曲（含谱面、音频、封面）。建议先原样编通，再替换 `assets/` 里的文件并改 `Plugin.cs` 中的曲目信息：

```powershell
dotnet new install ./templates/riz-song
dotnet new riz-song --name MyTrack --PluginId indie.my-track --output ./MyTrack
dotnet restore ./MyTrack/MyTrack.csproj --configfile ./NuGet.Config --packages ./.packages
dotnet build ./MyTrack/MyTrack.csproj -c Release --no-restore
```

安装曲包和选曲窗口（先关闭游戏）：
1. 把 `MyTrack/bin/Release/net6.0/` 里的 `MyTrack.dll`、`plugin.json` 和整个 `assets/` 放到 `<游戏目录>/BepInEx/RizToolbox/mods/indie.my-track/`。
2. 把本包的 `tools/tools.local-catalog/` 整个复制到 `<游戏目录>/BepInEx/RizToolbox/mods/`。

### 启用并查看曲目

在作者包目录打开 PowerShell 7.2 或更新版本，启动游戏后执行以下命令。把路径和曲包 ID 改成自己的配置。

```powershell
$game = 'D:/SteamLibrary/steamapps/common/Rizline'
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'indie.my-track,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
```

- 命令依次启用曲包和浏览器。确认两条回执的 `Succeeded` 均为 `True`。遇到失败时先看 `Message`，也可以在游戏目录的 `BepInEx/RizToolbox/status.json` 里核对插件状态。
- 进入 **开始 → 本地谱**，选择 **Tide Signal** 和 **Easy**。普通包仅能浏览和选谱，曲卡会隐藏 **PLAY**。用 `ILocalCatalogSelectionService.CheckPlaySupport()` 查询宿主是否支持开局。曲包无需声明工坊替换权限。

替换成自己的谱面/音频/封面的具体格式要求，以及没看到曲目时的排查步骤，见生成项目里的 `README.md`。
