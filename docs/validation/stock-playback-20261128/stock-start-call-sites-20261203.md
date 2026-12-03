# 官方谱开曲音频调用点的离线复核

固定原版映像中，`ProgressControl.Update` 的准备播放分支会用当前 Progress 的 `MusicPlayer` 调用 `MUGMusicPlayer.ResumeScheduled`。该方法依次调用 `Stop`、`set_time`、`SetPitch` 和 `PlayScheduled`。12 月 3 日的《Gleam》EASY 实测先记录到三个音频调用点，再记录到同一次原始 `ResumeScheduled` 从 `GameAssembly.dll+0x4012f3` 进入并正常退出。[音频调用](stock-early-seek-and-resume-callers-20261203.json) · [原始 Resume 回执](stock-successor-original-resume-20261203.json)

## 固定映像与调用点

| 文件 | SHA-256 |
| --- | --- |
| `GameAssembly.dll` | `853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79` |
| `UnityPlayer.dll` | `43fb0aea1b80c74963dae88ec7fc1c3c1993d893ce94d12972000fcc9b653ad1` |

原版 `ProgressControl.Update` 入口为 `0x400FE0`。当 `prepareToPlay` 为真、`prepared` 为假且场景时间超过 `playOffset` 时，方法从 Progress 的 `+0x38` 取出 Player，传入 `3.0f`，在 `0x4012EE` 调用 `ResumeScheduled@0x3FC060`，返回点为 `0x4012F3`。下表均为 `GameAssembly.dll` 的 RVA。

| 音频调用 | Resume 指令 RVA | Resume 返回 RVA | Replay 返回 RVA |
| --- | --- | --- | --- |
| `AudioSource.set_time@0x1511C00` | `0x3FC198` | `0x3FC19D` | 此路径无此调用 |
| `AudioSource.SetPitch@0x15117C0` | `0x3FC1FE` | `0x3FC203` | `0x3FBF83` |
| `AudioSource.PlayScheduled@0x15116D0` | `0x3FC225` | `0x3FC22A` | `0x3FBFAA` |

`ReplayScheduled@0x3FBE30` 的对应调用指令在 `0x3FBF7E` 和 `0x3FBFA5`。两条路径都可向音源写入 `1.0f` 后调度播放。另有一处在 `0x36AE5A` 调用 `SetPitch`（返回 `0x36AE5F`），随后在 `0x36AE7D` 尾跳至 `PlayScheduled`。尾跳不会为调度调用产生新的返回地址。

## 复核方法与证据边界

1. 用 `Get-FileHash -Algorithm SHA256` 核对本地原版文件。用 x64 PE 反汇编器从 `GameAssembly.dll` 中读取 `ProgressControl.Update`、`ResumeScheduled` 和 `ReplayScheduled` 的上述代码。按 PE 节表将 RVA 映射到文件偏移。
2. 对每条直接调用验证操作码 `E8`，并用 `指令 RVA + 5 + 有符号小端 rel32` 求得目标 RVA。返回 RVA 是该指令 RVA 加 5。核对 `ResumeScheduled` 通过同一 Player 的 `+0x10` 取 AudioSource。复核尾跳时按同一公式解码 `E9`，再确认其没有压入返回地址。
3. 对调度子调用，核对 `UnityPlayer.dll` 的 `0xBB6F49` 处直接调用 `EngineSetPitch@0xBBAD20`，返回 RVA 为 `0xBB6F4E`。调度路径和实际父调用的检查见 [原生调度子调用说明](../../2026-11-17_scheduled-engine-child-report.md)。

《Gleam》EASY 的 V3 记录确认目标 AudioSource 上的 `SetPitch` 正常退出，未采到其调用者或匹配的父调用。随后同一音源的 `EngineSetPitch` 从实际 `PlayScheduled` 父调用进入，并通过固定 Unity 调用指令的检查。Unity 内部的这条证据只能归属调度子调用。应采集第一次写入和外层调度实际使用的返回 RVA，再核对 `ResumeScheduled` 是否从 `0x4012F3` 进入、是否持有同一目标 Player 和 AudioSource，以及原调用是否正常退出。缺少上述归属证据时，跨曲接管继续拒绝。 [调用者诊断实现](../../../src/RizToolbox.Runtime/Hooks/NativePlaybackStockSourceHub.DestinationWriterEvidence.cs)
