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

用 `Send-ProbeControl.ps1 -ProbeId probe.r14.official-control -ExpectedRunId $run` 向该局发送一条命令。测试 Seek 时先暂停，再按请求指南保存命令前状态和原 SDK 回执。保持暂停直到宿主记下 `N2StockPlayback SAMPLE`，再导出当次宿主会话。正在刷新时可稍后重新导出到新的目录。 [发送与验证 Seek](../../../docs/Runtime-probe-control.md#issue-and-verify-one-official-seek)

```powershell
$status = Get-Content (Join-Path $dataRoot 'status.json') -Raw | ConvertFrom-Json
$eventExport = './exported-host'
./scripts/Export-Diagnostics.ps1 -DiagnosticsRoot (Join-Path $dataRoot 'diagnostics') `
    -SessionId $status.diagnostics.SessionId -OutputDirectory $eventExport
```

把导出的目录作为 `verify_official_seek.py --events` 的输入。SDK 回执记录命令结果，单独的 `N2StockPlayback SAMPLE` 记录实际游戏进度与媒体位置。
