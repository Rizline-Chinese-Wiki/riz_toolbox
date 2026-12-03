# 官方谱播放控制探针

这个可选测试插件用公开 SDK 接收官方谱的 Pause、Resume、SetSpeed 和 Seek 请求，同时记录同一局的时钟读回。它与常规安装分开发放。

## 构建并启用

GitHub Actions 的 Windows 构建提供独立附件 `RizToolbox-Official-CLI-Probes`，其中包含开局与播放控制两个插件。将所需插件目录解压到测试实例的 `BepInEx/RizToolbox/mods/`，即可跳到下方的启用步骤。

从仓库根目录用 .NET 8 SDK 构建。输出目录包含 `LiveN2.StockPlaybackProbe.dll` 与 `plugin.json`。关闭测试实例后，将这两件放入其 `BepInEx/RizToolbox/mods/probe.r14.official-control/`。

```powershell
dotnet build scripts/diagnostics/official-control-probe -c Release
Get-ChildItem scripts/diagnostics/official-control-probe/bin/Release/net6.0 -File
```

启动测试实例后，在开始游玩前启用探针。若宿主先返回 `waiting`，等 `status.json` 中插件激活后再开局。探针从激活后观察到的实际开局事件识别当前局。可使用已有的官方谱开局工具获取真实 `RunId`。 [官方谱开局命令行探针](../official-play-probe/README.md)

```powershell
$game = Read-Host 'Rizline 测试实例目录'
$dataRoot = Join-Path $game 'BepInEx/RizToolbox'
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId probe.r14.official-control -WaitSeconds 45
```

## 发送请求并导出事件

需要测开局时最早可用的暂停时，可在**仅本轮**的 Steam 启动命令中指定官方 EASY 谱面。启用此插件后，用开局探针启动同一张谱。示例命令如下。

```powershell
steam.exe -applaunch 2272590 --riztoolbox-pause-first-ready=chart.PastelLines.RekuMochizuki.0.EZ
```

插件等待本次激活后的首个真实开局。曲目吻合后 60 秒内，第一次收到同局 Pause 已就绪的 SDK 通知时，会核对控制租约并请求一次原版暂停。换局、过期、代际不符或已暂停都会结束此次意图。日志 `FIRST PAUSE RESULT` 保留请求结果，实际暂停可以用宿主 Paused 事件核对。

默认在本局游戏时钟就绪、控制器更换、暂停或恢复、以及命令完成后各采两次。游戏进度可能先于原生媒体时钟可读。1.1.5 起，变速服务可用性改变时会再采一对，因此首次暂停后即使一直停在暂停页，也能核对稍晚取得的媒体时钟。读数包含游戏进度、媒体是否可用或具体错误。

稳定播放期间会停采，避免在游戏线程上周期性核对原生时钟。测量较长时间内的媒体与 DSP 倍率时，可以在该次启动参数中加 `--riztoolbox-probe-continuous-clock`，每五秒再采一对。慢读取后会延后下一次采样。

用 `Send-ProbeControl.ps1 -ProbeId probe.r14.official-control -ExpectedRunId $run` 向该局发送一条命令。测试 Seek 时先暂停，再按请求指南保存命令前状态、实际发布的请求和原 SDK 回执。保持暂停直到宿主记下 `N2StockPlayback SAMPLE`，再导出当次宿主会话。正在刷新时可稍后重新导出到新的目录。 [发送与验证 Seek](../../../docs/Runtime-probe-control.md#issue-and-verify-one-official-seek)

```powershell
$status = Get-Content (Join-Path $dataRoot 'status.json') -Raw | ConvertFrom-Json
$eventExport = './exported-host'
./scripts/Export-Diagnostics.ps1 -DiagnosticsRoot (Join-Path $dataRoot 'diagnostics') `
    -SessionId $status.diagnostics.SessionId -OutputDirectory $eventExport
```

把导出的目录作为 `verify_official_seek.py --events` 的输入。SDK 回执记录命令结果，单独的 `N2StockPlayback SAMPLE` 记录实际游戏进度与媒体位置。
