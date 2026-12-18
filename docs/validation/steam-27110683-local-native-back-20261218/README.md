# 暂停菜单直接返回选曲

Steam 27110683，Windows x64，2026-12-18。使用隔离游戏副本和独立桌面，测试模组只引用公开 SDK。未模拟打击。

## 玩家看到的变化

暂停本地谱并选择原版「返回」，现在直接回到选曲页。先前会多弹出一个全部 Miss 的 LOCAL RESULT 窗口，玩家还要点一次 Return。

框架沿用 `PauseUIControl.Back` 和随后原版 `Update` 的确认。只在同一局确实结束、控制器和谱面身份仍一致、本地结果为未失败的 `Skipped` 时，才把这次请求交给现有的返回流程。SDK 仍能读到实际中断记录。单独的跳过标志不足以关闭结果窗。原版结算初始化会更新最佳成绩和检查成就，详见[调用点记录](../steam-27110683-local-ordered-reads-20261218/#原版入口核对)。

## 隔离游戏记录

| 曲目和操作 | 所见结果 | 请求到确认 |
| --- | --- | ---: |
| Tide Signal / Easy，暂停后返回，第一次 | 原版确认 Back，一次中断，未显示结算窗，回到 LevelList | 11.97 秒 |
| Tide Signal / Easy，独立进程复测 | 同上，浏览器再次显示一首曲目 | 12.06 秒 |
| Pulse Check / Easy，第一局结算重试 | 同一谱面第 2 局开始，未经过选曲页 | 10.01 秒 |
| 第 2 局暂停、继续、再次暂停重试 | 第 2 局未结算，第 3 局开始，未经过选曲页 | 9.45 秒 |
| 第 3 局结算后 Return | 回到 LevelList，三首曲目重新可见 | 11.24 秒 |

第一次游戏正常退出，日志检查器把主菜单开关状态也当成了指令。修正后重读同一份原始记录，再用新进程全程复测。两次 Back 都没有发出 `RequestReturn()`。每次回选曲后均确认本地会话已清理，原版结算调用增量为零，471 条原版最佳成绩摘要相同。

Pulse Check 使用与[直接重试验证](../steam-27110683-local-direct-retry-20261218/)相同的三曲目录。第 1、3 局均为 48 Miss 的失败结算，独立窗口与 SDK 记录逐项一致。没有覆盖玩家通关。继续指令返回后 3.602 秒内共 459 次更新，最大间隔 36.44 毫秒，没有达到 50 毫秒的间隔。开局维护窗口仍有 166.91 毫秒峰值。三个进程都记录了 CutOut 未激活和重复 Event System 警告，两次 Tide Signal 退出时还记录了 Unity JobTempAlloc 提示。尚未确定归因。

## 复现与构建

用同一批 LOCAL 和作者包安装文件夹示例。测试命令需要新的输出目录，且游戏未运行。

```powershell
./scripts/diagnostics/Test-LocalCatalog.ps1 -IsolatedGameDirectory $game -KitDirectory $kit -Out $out -RunSong -IsolatedDesktop -UseInstalledFolderDemo -TestFolderActivation -ResultAction PauseBack
```

- 游戏适配 97 项、音频与内容 1,142 项、运行时 415 项、引擎与传输 46 项、日志检查器 36 项通过。六组件构建、两个隔离映射进程、作者包示例和独立安装验证通过。
- 预检、安装、复装和卸载在同一隔离目录完成。卸载清单归零，移除 214 份受管文件和 8 份未改动的示例文件。原启用记录和 1,076 份原版文件内容未变。保留诊断记录。
- 本机实测 LOCAL 压缩包 SHA-256 为 `d0f77d772c421b5182da9f4f2887788a4dcc0c787f298f7331cfb064619cc526`，候选清单 SHA-256 为 `575b7a29d70758640369b03b1f3ac38a168a0d5093af0b412e4bf77121ce9aca`。这两个摘要只标识此次本机测试构建。
