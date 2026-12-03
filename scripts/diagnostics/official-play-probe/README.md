# 官方谱开局命令行探针

这是单独构建的测试插件。普通 RizToolbox 安装不带这个插件，Python 工具也不启动游戏或管理 Steam。它用于固定 Steam Windows x64 构建。宿主需包含 `game.main-menu.open-official-level-list`、`game.level-list.select-official-easy/…` 和 `game.level-list.play-official-easy/…` 三条诊断导航入口。

```powershell
dotnet build scripts/diagnostics/official-play-probe -c Release
```

由测试负责人将产出的 `OfficialPlayProbe.dll` 和 `plugin.json` 作为可选测试包启用。将 `$DataRoot` 指向该运行实例的 RizToolbox 数据目录，其中包含 `config`。

```powershell
py -3 scripts/diagnostics/official_play.py $DataRoot
py -3 scripts/diagnostics/official_play.py $DataRoot chart.PastelLines.RekuMochizuki.0.EZ --timeout 45
```

第一条读取活跃插件的状态。`Scene` 来自宿主的实际生命周期快照，`CurrentChartId` 是选曲页或当前运行中的实读谱面，`ChartId` 是请求目标。第二条保存一份绑定当次插件激活、游戏会话和 nonce 的请求。工具在标准错误输出阶段变化，在标准输出给出最终回执。退出状态为 `0` 时，宿主实际观察到了指定官方谱面的新 `RunStarted`。`play-returned` 仅表示原版按钮处理函数返回。`2` 表示命令被拒绝、会话发生变化或规定时间内没有收到启动回执。超时后先读状态，CLI 不重发请求。

可以从稳定的主菜单或官方选曲页发起。停留在标题等其它场景时，CLI 会显示场景并拒绝请求。探针调用实际主菜单项进入 `LevelList`，通过原本的歌曲和难度操作选择当前唱片上唯一匹配的官方 EASY 谱面。找不到该谱面时会报告当前唱片不匹配。Play 必须有唯一可交互的原版按钮和合法的原版 Submit 路由。空焦点可以通过原版 EventSystem 选择该按钮，已有其它焦点、弹窗、转场锁或变化的谱面会阻止提交。原版解锁条件、开局和结算继续负责游戏流程。插件只读生命周期观测，没有补造 Run 或任何结算调用。
