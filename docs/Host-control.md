# 宿主控制与插件包更新提示

运行中的 Loader 通过 `BepInEx/RizToolbox/command.json` 接收命令。在解压后的 `delivery` 目录使用 PowerShell 7.2 或更新版本运行脚本，加上 `-WaitSeconds` 可以直接看到这条命令的处理结果。

```powershell
$game = 'D:/SteamLibrary/steamapps/common/Rizline'
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action status -WaitSeconds 10
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action set-language -Language zh-Hans -WaitSeconds 10
```

插件 ID 从实际 `status.json` 的 `plugins` 中选取。安装 Runtime-basic 后，可分别发送以下命令停用、启用主题：

```powershell
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action disable -PluginId basic.theme -WaitSeconds 10
$result = ./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId basic.theme -WaitSeconds 10
$result.Receipt | Format-List
```

看返回对象的 `Outcome`。启用命令返回 `waiting` 时，宿主已记录启用意愿。配合正数 `-WaitSeconds` 使用 `-AwaitActivation`，可在同一次调用中等待依赖就绪。命令行只认同一会话中版本号大于回执 `activationAfterRevision` 的状态，忽略宿主处理命令前的定时快照。原始回执保留在 `Receipt` 中。超时仍为 `waiting` 时可稍后查询 `status.json`。版本号缺失或无效时无法确认结果，工具不会重发命令。

| Outcome | 含义 |
| --- | --- |
| `succeeded` | 操作成功。查询状态时，对应快照已经写入。 |
| `waiting` | 已记录启用意愿，插件正在等待依赖或能力。 |
| `rejected` | 宿主拒绝请求，原因见 `Receipt.errorCode` 和 `Receipt.errorMessage`。 |
| `failed` | 执行或清理出错，详情见回执与宿主日志。 |

`-WaitSeconds` 接受 1 至 300 秒。脚本从活动的 `status.json` 读取会话 ID 和 `commandReceiptVersion=1`，再发送请求。宿主约每 500 毫秒检查一次邮箱，执行依赖游戏主线程响应。脚本在同目录的 `command-result.json` 中核对会话、命令 ID、动作及目标插件。超时后结果仍未知，可凭命令 ID 核查回执和日志。脚本不会自动重发。

发送单条命令时，省略 `-WaitSeconds` 或传 0，脚本写入请求后立即返回 `Dispatched=false`，表示尚未确认处理结果。这个模式也可用于缺少回执功能的宿主。邮箱只保留最新一条请求和回执。等待期间，第二个脚本实例会提示邮箱被占用。其他直接写文件的工具也应逐条发送。

## 一次启用或停用多个插件

启动游戏后，在 `status.json` 的 `plugins` 列表中确认目标插件已被发现。以下命令依次启用官方谱控制、LOCAL 结算和恢复后判定探针。

```powershell
$probes = 'probe.r14.official-control', 'probe.sdk15.local-result-score', 'probe.r24.stock-judgement'
$results = ./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds $probes
$results | Format-Table PluginId, Outcome, Id, Message -AutoSize -Wrap
```

`-PluginIds` 接受 PowerShell 字符串数组。用 `pwsh -File` 启动脚本时，传入一个逗号分隔的字符串。`-Action disable` 按同样的顺序停用插件。

脚本在整个批次持有邮箱锁。它收到同一宿主会话的匹配成功回执后才发送下一条。每项默认等待 10 秒，可用 `-WaitSeconds` 设置为 1 至 300 秒。

结果按输入顺序返回，宿主回执附在各项的 `Receipt` 中。所有项都成功时退出码为 0，其余批次结果的退出码为 1。收到 `waiting`、`rejected` 或 `failed` 回执，超时或检测到宿主切换时，后续项标为 `not-sent`。`unknown` 表示命令已写入，结果还需核对。遇到 `waiting` 可检查依赖和能力。遇到 `unknown` 可用 `Id` 核对回执和日志。确认状态后，可重新发送仍需执行的命令。

## 停用本次 SDK 会话

```powershell
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action shutdown -WaitSeconds 10
```

`shutdown` 在记录的游戏主线程上取消后台命令处理、停用插件、释放适配器和包上下文，并取消剩余调度请求；本帧不再运行 Adapter tick 或发布 `FrameUpdate`。这条命令不调用游戏退出。停用后 SDK 不再接受命令，重新启用需要重启游戏。

最终状态包含 `stopped=true`、`stopReason="command"`、实际 `plugins` 状态和 `shutdownFailures`。清理某一步抛错时，宿主会记录并继续尝试其他步骤。`shutdownFailures=[]` 只表示顶层停机步骤没有抛错；提供方内部记录的资源清理失败和待原生退出责任仍以日志、资源计数及独立验证为准。永久原生桥保持原有生命周期，不在后台线程强制卸钩。

原生验证计划里的 shutdown 仍保留其退出测试游戏的行为，与上述普通宿主命令有不同调用入口。

## 插件包磁盘变化

后台每5秒检查已经加载的插件包，完成后把不可变结果送到主线程，供 `status.json` 输出：

```json
{
  "packageUpdates": [
    {
      "pluginId": "basic.theme",
      "restartRequired": true,
      "changedFiles": ["RizToolbox.BasicPlugins.dll"],
      "message": "Package files changed on disk; restart is required. ..."
    }
  ]
}
```

首次检查前 `restartRequired` 为 `null`。后续检查报告相对已加载包快照的新增、修改和删除；文件恢复到原快照后提示消失。无法验证包目录时会报告需要恢复文件并重启。新增的整个包目录要重启后才会被发现。

检查不重新加载 DLL，不改包文件或当前插件实例。包扫描只读取不可变目录和指纹，不持有会阻塞主线程停机的扫描锁。停机后完成的旧扫描结果不会再发布。游戏主线程阻塞时，提示发布和状态写入也会延后。

这些改进参考了 [RD-InFalsus-Mod 的薄加载入口和停机调用](https://github.com/REDDRAGON-HL/RD-InFalsus-Mod/blob/617153d0183128c5e1d7d60acfd872bbb64cd6e8/CustomSong/Source/Mod/Entry.BepInEx.cs)，以及[文件变更在生命周期中处理的组织方式](https://github.com/REDDRAGON-HL/RD-InFalsus-Mod/blob/617153d0183128c5e1d7d60acfd872bbb64cd6e8/CustomSong/Source/Mod/CustomSongCore.cs)。实现使用本项目已有的主线程调度、包指纹和 scope 清理；未复制其代码或异游戏偏移。
