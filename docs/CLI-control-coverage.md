# 命令行控制链路覆盖

这份清单只描述仓库中已有的离线脚本和邮箱协议。它不启动游戏，也不把
`shutdown` 解释成关闭游戏进程。

| 阶段 | 当前入口 | 覆盖情况 |
| --- | --- | --- |
| 启动游戏进程 | 无 | `official_play.py` 需要一个已经运行且有新心跳的宿主；它不会调用 Steam、`Process.Start` 或启动器。 |
| 选官方曲 | `scripts/diagnostics/official_play.py <data-root> <chart-id>` | 已覆盖。脚本把精确的 `.EZ` ChartId 写入 `probe.stock-official-play` 邮箱，并等待同一 activation/session 的 `started` 或 `refused` 回执。可接受的起点是 `GameStart`、`MainMenu`、`FakeMainMenu`、`LevelList` 和 `LevelOver`。 |
| 选 LOCAL 曲 | 无通用 CLI | LOCAL 选曲由插件自己的 catalog/selection 服务完成；仓库没有一个通用脚本用曲名或 ChartId 直接选 LOCAL 曲。 |
| 暂停、继续、重试、返回 | `scripts/Send-ProbeControl.ps1 -Action pause|resume|retry|back` | 已覆盖。请求绑定当前 probe session、observed run 和 controller generation，结果从 `control-result.json` 读取。`skip` 也在同一邮箱协议中，另有 `set-speed`；两者不属于本清单的基本闭环。 |
| 结算/结果 | `scripts/diagnostics/official_resume.py`、`official_controls.py`、`check_local_catalog.py` | 只做观察和证据校验。它们读取 `RunFinished`、`LevelOverControl.SetDetails`、成绩和返回事件，没有 `settle` 或 `result` 命令。 |
| 从结果返回选曲 | 无通用 CLI | `back` 是曲内控制；LOCAL 结果页的 `Return` 由结果窗口/提供方路径处理，验证器只确认最终 `LevelList`。 |
| 停用 RizToolbox 会话 | `scripts/Send-HostCommand.ps1 -Action shutdown` | 已覆盖。它在游戏主线程停用 SDK 会话并写入最终 `status.json`。 |
| 关闭游戏进程 | 无 | `shutdown` 不调用游戏退出；当前 CLI 没有 `close`/`quit`/进程终止动作。进程关闭只能作为外部生命周期或 `closure.json` 证据观察。 |

当前基本控制发送器的动作集合是 `pause`、`resume`、`retry`、`back`、`skip` 和
`set-speed`（见 `scripts/Send-ProbeControl.ps1` 和
`examples/RizToolbox.Examples/ModuleControlMailbox.cs`）。SDK
虽然定义了 `GameplayControlAction.Seek`，但这个邮箱发送器和示例 mailbox 都没有
接受 `seek`；`official_controls.py` 中出现的 Seek 只用于既有证据校验，不能当作
当前 CLI 入口。因此，当前没有可复现的 `settle`、`result`、`close` 或 `seek`
命令。

## 离线验收

以下命令只运行临时目录夹具和现有证据验证，不接触真实游戏：

```powershell
pwsh -NoProfile -File scripts/Test-HostCommandSender.ps1
```

```powershell
Push-Location scripts/diagnostics
try {
    python -B -m unittest discover -s . -p 'test_official_play.py'
    python -B -m unittest discover -s . -p 'test_official_seek.py'
    python -B -m unittest discover -s . -p 'test_local_catalog.py'
}
finally { Pop-Location }
```

当前仓库附带的 `cli-control-r1` 记录也可以直接做一个只读闭环断言：

```powershell
$p = 'docs/validation/steam-27110683-rc271-player-creator-20270102/cli-control-r1'
python -B -c "import json,pathlib; p=pathlib.Path(r'$p'); c=json.load((p/'catalog.json').open()); q=json.load((p/'closure.json').open()); assert c['resultAction']=='RetryAndReturn' and c['returnedTo']=='LevelList' and c['localLevelOverClaims']==2; assert q['closed'] is True and q['exitCode']==0; print('CLI control evidence: PASS')"
```

该复核中的 `closure.json` 只能证明记录的进程已结束；它不是一个可以发送给
游戏进程的 CLI `close` 命令。对新采集的完整事件目录，仍可按其参数运行
`scripts/diagnostics/check_local_catalog.py`；该脚本只读取事件和证据文件，不发送
控制请求。
