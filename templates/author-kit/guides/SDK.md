# SDK 与原版界面

[返回 Creator](../README.md)　·　请在解压后的 Creator 根目录运行命令。

[扩展 Fast / Late 示例](#扩展-fast--late-示例)　·　[在游玩和暂停时显示连击](#在游玩和暂停时显示连击)　·　[观察原版方法](#观察原版方法)　·　[先查 SDK 能力](#先查-sdk-能力)　·　[让玩家选择本地 ZIP](#让玩家选择本地-zip)　·　[只对本地游玩生效的操作](#只对本地游玩生效的操作)　·　[在原版设置中加一个菜单](#在原版设置中加一个菜单)

## 扩展 Fast / Late 示例

[首页的第一个模组](../README.md)使用 `ctx.Results.AddSection` 把一行摘要放到结算页。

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

启用 [JudgementAnalysis](../samples/JudgementAnalysis/Plugin.cs) 后游玩一局，回到主菜单或选曲页，打开「设置 → 上局判定」。关闭日志或结算行仍可回看。示例只要求逐音符观察服务。结算、界面、模组设置和场景服务均为可选。用 `ctx.Menu.AddSettingsButton` 注册按钮，点击时才调用 `ctx.Menu.ShowMessage`。与 TimingReport 同时启用会重复显示 Fast / Late。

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

像 [SongScores](../samples/SongScores/Plugin.cs) 一样，在 `plugin.json` 的 `optionalCapabilities` 声明 `riz.mods.installed`。在 `OnEnable` 中注册列表，实际执行功能时读取选择。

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

在后续帧读 `pending.Snapshot`，也可以异步等待 `pending.Completion`。检查返回记录的 `State`、`Error` 和 `Receipt`。取消、拒绝和结果未知都会返回记录。不要在游戏线程同步等待，也不要在异步回调中直接访问游戏。重试是否进入新局要看后续开局事件。完整示例见 [PlayKeys](../samples/PlayKeys/Plugin.cs)。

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

在解压后的 Creator 根目录运行以下两条命令，创建一个可直接修改的 [LiveInfo](../samples/LiveInfo/Plugin.cs) 项目并预览。预览会执行模组代码，请只运行可信项目。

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

查看 [HookMonitor](../samples/HookMonitor/Plugin.cs) 了解如何按同一方法的调用编号配对、按局次统计判定，以及在一个回调不可用时继续观察其他方法。`After` 只说明方法返回，实际重试请核对局次变化。订阅在模组停用时自动释放。

## 先查 SDK 能力

先在 Creator 根目录查一次所需能力，命令不读取游戏进程。

```powershell
.\riz.cmd doctor --capability riz.gameplay.controls
```

结果包括 `ctx.Gameplay`、适用场景、成绩影响和恢复方法。声明 `requiredCapabilities` 后可以直接读对应属性。可选功能使用 `ctx.Optional<T>(id)` 并检查返回值。使用 `SdkCapabilityGuide.Find(id)` 可以得到同一份说明，查询不会启动游戏模块。

打开 Creator 根目录的 `sdk/API.md` 查看各项能力的用途、使用条件、C# 服务查询示例和接口成员。机器可读索引在 `sdk/sdk-contracts.json`。以下命令需要 PowerShell 7.2 或更高版本，无需启动游戏。

```powershell
$r = ./Get-RizCapabilities.ps1 -SdkDirectory ./sdk -PluginManifest ./samples/LiveInfo/plugin.json
$r.plugin.sdkInRange
$r.plugin.required | Format-Table id, state, usage
$r.capabilities | Where-Object area -eq '设置' | Format-List id, example, limit, members
```

`Declared` 表示引用包声明了该服务，`Reserved` 表示仅预留 ID，`Missing` 表示 SDK 未声明。用 `-Json` 可导出结果。实际能否使用取决于游戏版本、当前场景和宿主状态，需在运行时检查返回值。

## 让玩家选择本地 ZIP

在 `plugin.json` 声明 `riz.packages.catalog`，通过 `ctx.Packages` 使用目录服务。参考[获取模组](../samples/ModManager/Packages.cs)的 `OpenPackages` 和 `ConfirmRequest`。首次查询会创建 `BepInEx/RizToolbox/Inbox`，初始列表只含文件名、大小和修改时间。当前实现只读取本机文件，不下载或执行插件。

| 调用 | 回执 |
| --- | --- |
| `QueryAsync(scope.Lifetime)` | 收件箱、已登记的外部模组、待办和跳过的异常条目数量 |
| `RequestAsync(PackageChange.Import, file, cancellation: scope.Lifetime)` | 选中 ZIP 的摘要和待办编号 |
| `RequestAsync(PackageChange.Update, file, installed, scope.Lifetime)` | 目标模组当前版本、归属记录摘要和更新包摘要 |
| `RequestAsync(PackageChange.Remove, null, installed, scope.Lifetime)` | 申请卸载已登记的外部模组 |
| `WithdrawAsync(request, scope.Lifetime)` | 撤销本模组提交的待办 |

在主线程发起操作。保存任务，在帧回调中检查 `IsCompleted` 后再读回执，避免阻塞游戏。文件读取和摘要计算在后台执行。服务每个作用域同时接受一个操作。场景结束时取消未提交的工作，已写入的待办会保留。每个 ZIP 最大 64 MiB，最多显示 256 个文件、512 个模组归属记录和 32 条待办。

让玩家先用原版确认框选择文件。成功回执只表示已提交待办，退出游戏后仍需使用 Player 的「待办」复核。安装器会重新读取 ZIP、核对摘要、模组版本、依赖与文件归属。将模组更新交给玩家时，保留 `plugin.json` 的 ID 并提高版本号。退出游戏后，玩家也可直接在「导入 ZIP」选择新版。Player 只更新它曾导入且文件完整的模组，保留玩家原有启停选择。单曲同名保留，主题同 ID 拒绝覆盖。外部安装器的 `IPackageInstaller` 分离目录查询、检查、确认执行和撤销。游戏内模组拿不到文件替换接口。

## 只对本地游玩生效的操作

[Practice](../samples/Practice/Plugin.cs) 展示如何在一次失误后请求原版暂停。它只引用 SDK，依赖 `riz.gameplay.judgements`、`riz.gameplay.controls` 和 `riz.mods.installed`。

1. 读取真实回调的 `OriginalReturned`、`RuntimeNote`、`CountersBefore` 和 `CountersAfter`。只记录关联音符的计数变化。不要在判定回调里执行游戏控制。
2. 在下一次帧事件读取 `ctx.Gameplay.GetState()`。`LocalAttempt` 只在宿主确认了本地曲目、当前控制器、谱面与独立结算保护时有值。核对 `SessionId`、`ObservedRunId` 和 `SceneGeneration`。缺失时不请求。
3. 将该快照原样传给 `ctx.Gameplay.Request`。它会绑定已观察到的本地局次，执行前重新核对保护和局次。只允许本地游玩的模组仍需先检查 `state.LocalAttempt`。显式使用 `Acquire` 和 `Submit` 时要自行填写 `RequiredLocalAttempt` 并释放租约。
4. 在后续帧读取 `command.Snapshot`，区分排队、执行、拒绝、已返回和结果不明。遇到未知结果时不要自动重发。模组停用时尚未执行的请求会取消，玩家仍可操作原版暂停菜单。
5. 确认回执属于自己、原版已经暂停且局次一致后，用 `AddPauseSection` 在原版暂停菜单补一行失误原因。示例把 `riz.ui.windows` 和 `riz.runs.read` 声明为可选能力。没有空位时保留原版暂停，继续、换曲或停用时撤回提示。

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

玩家包使用的 [ModManager](../samples/ModManager/Plugin.cs) 把每一行菜单文字和对应操作写在一起。按功能查看[已安装](../samples/ModManager/Installed.cs)、[本地内容](../samples/ModManager/LocalContent.cs)、[获取模组](../samples/ModManager/Packages.cs)和[关于与诊断](../samples/ModManager/Diagnostics.cs)。

管理其他托管模组还要声明 `riz.mods.installed`。用 `ctx.InstalledMods.Read()` 取出当前快照，再把其中的一项交给 `RequestActivationAsync(item, enable)`。宿主会显示带有请求方、目标和版本的原版确认框。请在后续帧读取已完成的任务，避免阻塞游戏线程。`Waiting` 表示启用请求已记录，缺少的依赖或能力就绪后才会运行。原版入口不可用时应报告失败。

后台播放示例单独使用 SDK 的 `IBackgroundPlayService`，不要求安装 PlayKeys。先在前台开局，再切出窗口。已失焦或已暂停时不会自动恢复。宿主为同一进程的多个模组共享一个窗口监听，最后一个模组停用后才释放。示例集含十三个 ZIP。开发面板使用上面的专用命令安装。其余示例可单独解压到 `BepInEx/RizToolbox/mods/`。请按需选择。
