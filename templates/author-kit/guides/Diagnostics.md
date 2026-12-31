# 调试与排错

[返回 Creator](../README.md)　·　请在解压后的 Creator 根目录运行命令。

[打开开发面板](#打开开发面板)　·　[查看模组运行情况](#查看模组运行情况)　·　[从游戏日志读取一局结果](#从游戏日志读取一局结果)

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
| 显示局内信息 | [LiveInfo](../samples/LiveInfo/Plugin.cs) | 用 `ctx.UI.AddHudSection` 和 `AddPauseSection` 显示原版统计，结算只记录匹配当前局次的最终成绩 |
| 统计判定和偏差 | [JudgementAnalysis](../samples/JudgementAnalysis/Plugin.cs) | [回看上局判定](SDK.md#回看上局判定)，区分原版结算和末次采样。有可换算为毫秒的偏差时才显示四档 |
| 观察原版方法 | [HookMonitor](../samples/HookMonitor/Plugin.cs) | 按局次和调用标识配对。中途启用时只统计启用后的回调，旧局的迟到结算不会清空本局计数 |
| 查看会话、回调和耗时 | [DeveloperPanel](../samples/DeveloperPanel/Plugin.cs) | 仅由 Creator 在开发模式安装，使用公开的只读诊断接口 |
| 在本地谱失误后暂停 | [Practice](../samples/Practice/Plugin.cs) | 只对原版返回后确实增加的计数做反应。通过保护中的局次和控制权请求原版暂停 |
| 注册快捷键 | [PlayKeys](../samples/PlayKeys/Plugin.cs) | 检查按键占用和当局状态。重试从原版暂停菜单发起 |
| 切窗后保持播放 | [BackgroundPlay](../samples/BackgroundPlay/Plugin.cs) | 进入游玩后再切窗。手动暂停保留。单独安装，离开时漏键仍算 Miss |
| 在设置里管理模组 | [ModManager](../samples/ModManager/Plugin.cs) | 复用设置栏与确认框，管理启停、开关和列表选项 |
| 在选曲页查分 | [SongScores](../samples/SongScores/Plugin.cs) | 在原版设置中选择显示范围，点查分按钮时只读一次当前曲卡 |
| 查询歌曲和成绩 | [SongBrowser](../samples/SongBrowser/Plugin.cs) | 只在当前曲包选中官方 EASY。确认卡片后再请求原版 Play |
| 从文件夹导入自制谱 | [LocalLibrary](../samples/LocalLibrary/Plugin.cs) | 每首歌一个目录，进入主菜单或选曲页时刷新。由现有 LOCAL 浏览器选谱 |
| 修改界面颜色 | [Theme](../samples/Theme/Plugin.cs) | 颜色随作用域释放。选曲和主题示例在构建作者包时会带上 Basic 实现源码 |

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
