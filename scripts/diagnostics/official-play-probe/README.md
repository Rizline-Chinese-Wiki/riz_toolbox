# 官方谱开局命令行探针

这是单独构建的测试插件。普通 RizToolbox 安装不带这个插件，Python 工具也不启动游戏或管理 Steam。它用于固定 Steam Windows x64 构建。宿主需包含 `game.title.continue`、`game.main-menu.open-official-level-list`、`game.level-list.select-official-easy/…`、`game.level-list.play-official-easy/…` 和 `game.level-over.return-official-level-list` 五条诊断导航入口。

```powershell
dotnet build scripts/diagnostics/official-play-probe -c Release
```

将 Release 输出的 `OfficialPlayProbe.dll` 和本目录的 `plugin.json` 放入测试实例的 `BepInEx/RizToolbox/mods/probe.stock-official-play/`，启动宿主。新装插件需要单独启用。在仓库根目录用 PowerShell 7 执行以下命令。

```powershell
$Game = 'D:\SteamLibrary\steamapps\common\Rizline'
$DataRoot = Join-Path $Game 'BepInEx/RizToolbox'
./scripts/Send-HostCommand.ps1 -GameDirectory $Game -Action enable -PluginId probe.stock-official-play -WaitSeconds 45
```

宿主收到启用命令后可能先返回 `waiting`。加上 `--wait-ready` 可等待探针发出新状态，随后开始计算开局超时。从标题出发默认等待 240 秒，主菜单、选曲或结算页默认 60 秒；可用 `--timeout` 指定 2 至 300 秒。

```powershell
py -3 scripts/diagnostics/official_play.py $DataRoot --wait-ready 240
py -3 scripts/diagnostics/official_play.py $DataRoot chart.PastelLines.RekuMochizuki.0.EZ
```

要接着测暂停、变速或跳转，用以下命令开局。它等待宿主启用播放控制探针，并检查两个探针的心跳都来自这次启动。控制探针加载失败或仍留着上次运行的状态时，命令会在开局前报出原因。

```powershell
py -3 scripts/diagnostics/official_play.py $DataRoot chart.PastelLines.RekuMochizuki.0.EZ --require-controls --wait-ready 240
```

第一条读取活跃插件的状态。`Scene` 来自宿主的实际生命周期快照，`CurrentChartId` 是选曲页或当前运行中的实读谱面，`ChartId` 是请求目标。第二条保存一份绑定当次插件激活、游戏会话和 nonce 的请求。工具在标准错误输出阶段变化，在标准输出给出最终回执。退出状态为 `0` 时，宿主实际观察到了指定官方谱面的新 `RunStarted`。`2` 表示命令被拒绝、会话发生变化或规定时间内没有收到启动回执。超时后先读状态，CLI 不重发请求。

可以从原版 `GameStart` 标题、稳定主菜单或官方选曲页发起。标题步骤等待原版按钮启用以及游戏准备 `MainMenu` 转场，核对按钮原有监听后执行 `GameStart.TriggerGameStart`，再等待宿主观察到新 `MainMenu`。游戏窗口或框架模态窗口需要人工完成，探针会拒绝该请求。其它场景也会原样报告并拒绝请求。暂不可用的原生理由随状态更新与超时回执输出。

探针调用实际主菜单项进入 `LevelList`，通过原本的歌曲和难度操作选择当前唱片上唯一匹配的官方 EASY 谱面。找不到该谱面时会报告当前唱片不匹配。Play 等待原版预览切换到选中歌曲且原版 `ClipLength` 达到 0.1 秒，再在唯一可见、可交互的原版按钮上调用鼠标左键点击使用的 `Button.Press`，由原版 `m_OnClick` 执行 `PlayLevel`。该命令保留当前选择和系统焦点。弹窗、转场锁或变化的谱面会阻止调用。`play-returned` 表示原版按钮返回，且实际卡片已进入启动状态。之后仍需观测 `RunStarted`。原版解锁条件、开局和结算继续负责游戏流程。插件只读生命周期观测，没有补造 Run 或任何结算调用。

连续测试两首时，等第一首出现结算页，再用同一条命令传第二首的谱面 ID。探针核对已结束的上一局，调用原版返回动作。状态进入 `leaving-result` 后，只有实际切换到新的 `LevelList` 才开始选下一首。第二首成功回执包含新的 `RunId`。

标题路由的离线资源证据来自 `Rizline_Data/level1`，SHA-256 `08312bc6a24bfc83c5ce94fdde9d30f67621d3cff738dc1c4c0e5500ec156748`。组件路径 ID 134 指向 Button 路径 ID 147 和标题进度组件 ID 84，Button 依序包含 13 个持久监听。`StartNextScenePrepared(float)` 使用已准备的目标，并保留其余的转场、动画与输入处理。离线回归验证命令状态机，实机还需确认现场实例通过校验。

## Steam 实测

同一 Steam 进程用两条命令先后开局《Pastel Lines》EASY 和《Gleam》EASY。第一条从标题发起，第二条从第一局结算页发起。两次均收到与目标谱面相符的游戏开局事件和结算事件，RunId 各自独立。

在候选 `856e03ab` 上，两首均通过独立的播放控制探针验证了 0.75 倍和恢复 1 倍。倍率按同一时钟版本中的媒体时间增量除以 DSP 时间增量计算。本次没有执行 Seek。Gleam 等待首次暂停时的连续慢帧已消失，换曲时仍有一次约 25 秒的维护。[双曲速率与慢帧对照](../../../docs/validation/stock-playback-20261128/stock-successor-wait-and-speed-20261203.json)

候选 `67c679ee` 上，同一命令行流程分别测试了向后和向前跳转。两曲都因渲染对象已归池而被拒绝，原暂停位置保持，随后可恢复至结算。[双曲跳转实测](../../../docs/validation/stock-playback-20261128/official-cli-seek-20261203.md)
