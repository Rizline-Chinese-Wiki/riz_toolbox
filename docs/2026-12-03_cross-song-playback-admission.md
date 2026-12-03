# 官方曲目换局的播放源接管条件

第二局需要自己的 `ProgressControl` 初始化凭据。上一局曾发布可接管的时钟，只能满足前任条件。当前证据支持重用现有 `LevelControl.Start` 回调来检查前置根对象，尚未证明它每次都先于目标 `ProgressControl.Start.MoveNext` 的第一次原调用。因此本报告给出验证与实现条件，运行时行为保持现状。

## 现有证据

| 观察 | 结论 |
| --- | --- |
| 11 月 28 日由《竹》切到《Pastel Lines》，第二局 Pause/Resume 成功，SetSpeed/Seek 均在派发前返回错误 18。原始 `pastel-31408-pause-status.json` 和 `pastel-31408-resume-status.json` 的原因为 `no unconsumed armed predecessor for an observed initializer`。 | 首局有 Fresh source 仍可能从未获得可接管的 Clock。官方 Pause/Resume 的命令回执不能证明音源接管。[实测记录](validation/stock-playback-20261128/README.md) |
| 12 月 3 日 01:09:17.141Z 和 01:09:26.615Z 的 Steam 日志中，第二局 `sameProgress=False`，前任 `priorClock=armed`、`priorClockCanTransfer=True`。目标 `latestInitializerOrdinal=0`、`latestInitializerPhase=0`、`initializationBlocked=0`，返回 `No watched actual Start belongs to this observed Progress`。 | 即使已经有可接管的前任 Clock，目标换了 Progress 后仍缺实际 Start 凭据。可从本机 `D:/SteamLibrary/steamapps/common/Rizline/BepInEx/RizToolbox/toolbox.log` 按时间与原错误检索。 |
| 普通交接先调用 `RequireFreshAdmission`。Unity backing 已退休、backing/音频或 lower pitch 被阻塞、初始化未消费、native 状态异常等均可能拒绝。已发布的 backing watch 退休后保留原身份，活跃验证会拒绝其退休阶段。 | 日志中的 `initializationBlocked=0` 只描述 initializer 对应的标志。仍需保留普通交接的独立 backing、活动和生命周期检查。[普通分支](../src/RizToolbox.Adapter/Gameplay/NativePlaybackStockClockRouter.Successor.cs#L185) · [原生准入](../native/RizToolbox.PlaybackSourcePrototype/PlaybackSourceContext.cpp#L1242) · [backing 退休](../native/RizToolbox.PlaybackSourcePrototype/PlaybackUnityBackingWatch.inc#L251) |

## 在第一段 Start 前取得目标 Progress

现有 `LevelControl.Start` 原生入口已发布 `Before` 与 retained observer，在原调用前持有其确切 receiver。候选链为 `LevelControl.levelInformation`（`+0x20`）→ `LevelInformation.progressControl`（`+0x28`）→ `ProgressControl.levelInformation`（`+0x20`）回指。正式验证需核对线程、入口归属、三个独立精确根句柄和双向引用，并将同一对象与之后的官方 getter 参数及提交的 controller/information/run 关联。候选观察应共享现有物理入口，失败时照常执行官方原调用。现有 LOCAL getter 回调只向已认领的 LOCAL activation 发放参数与结果，官方路径不可借用该权限。宿主 `GameEventObserver` 虽已能在轮询中借根，但它以 `isPlaying && timeReady` 提交 RunId，且 controller 通常在 getter 内才写入 Information，轮询结果无法给出第一段 Start 之前的保证。[原调用前的 observer](../src/RizToolbox.Runtime/Hooks/ExactHookBroker.LocalInitializationIsolation.cs#L449) · [现有根与字段验证](../src/RizToolbox.Adapter/AudioContent/NativeLocalRunInitializationBoundary.cs#L169) · [布局](../src/RizToolbox.Adapter/AudioContent/NativeLocalRunTerminationBoundaryState.cs#L701) · [宿主观察](../src/RizToolbox.Adapter/GameEventObserver.cs#L138)

固定 GameAssembly 中，`LevelControl.Start`（`0x3ea580`）在 `0x3ea935` 调用 LevelStart delegate，至 `0x3ecdfe` 才写 `loadOver=true`。`ProgressControl.Start.MoveNext`（`0x404990`，固定 464 字节 SHA-256 `3eb62e2d6e6e515b3f9d5abe5971eb942b46de3e87c51b74b23728c9a38563f5`）在状态 0 的路径先调用 `AudioSource.set_volume`（`0x404a5f`），建立等待对象后返回 AL=1（`0x404ab5`）。该段不检查 `LevelInformation.loadOver`，因此等待条件无法证明上述父入口早于状态 0。状态 1 经精确 `set_clip` 子调用（`0x404b01`），再内联写入新 player 的 source 和 Progress 的 player（`0x404b27`、`0x404b37`）。现有 native journal 在进入前就按保留的 Progress 判定：未匹配的 receiver 继续执行原函数而不会产生初始化票。[入口与字段次序](validation/local-initialization-order-20261023/next-initialization-isolation.md) · [固定函数身份](../src/RizToolbox.Adapter/Gameplay/NativePlaybackStockCodeProfile.cs) · [native 分类](../native/RizToolbox.PlaybackSourcePrototype/PlaybackProgressWatch.inc#L35) · [native 凭据检查](../native/RizToolbox.PlaybackSourcePrototype/PlaybackSourceContext.cpp#L278)

放行前的最小现场证据是同一官方 session 中旧曲结束、现有 Start Before→候选双向引用→目标 enum 状态 0 Before 和 AL=1 物理退出→同 enum 状态 1、确切子调用和 AL=0 物理退出→宿主提交同一目标 run 的顺序。记录事件序号、帧、线程和根对象身份比较，并在旧局未暂停及旧局曾以可信 1× 发布 Clock 两种路径各复核一次。当前诊断只投影已受监视的 initializer，空记录不能反推出未受监视调用的入场顺序。若已持有的 Start 回调晚于状态 0，应先找到并验证一个确切更早的现有入口，不能在 AL=0 或第一次 Pause 后回填记录。

## 通过时序验证后的最小实现

1. 增加一个由同一物理组持有的目标 host-only Progress/resource 候选。在已验证的早期回调里根住目标，绑定资源引用与修订，限制为初始化相关事件，直到它晋升为正式三 watch。现有 `BindHostProgressWatch` 只接受空的 player/Progress/LogicalGate，普通 pending Progress 必须有已存在的 player，因此两者都不能直接为这个阶段登记。需要让旧 watch 的退出与新候选的晋升分别由精确回执管理。 [现有 watch 限制](../native/RizToolbox.PlaybackSourcePrototype/PlaybackProgressWatch.inc#L101)
2. 有前任 Clock 的情况保留现有的两条分支。清洁边界走原有普通 handoff。目标已开始初始化时，以它的实际完成票走 `BeginCrossRunInitializationHandoff`。已核实的 1× 与其他已核实速率执行相同身份检查，旧局的速率和租约不继承。旧 Clock 的关闭仍允许原来支持的精确接管，物理故障保持拒绝。 [普通交接](../src/RizToolbox.Adapter/Gameplay/NativePlaybackStockClockRouter.Handoff.cs) · [初始化交接](../src/RizToolbox.Adapter/Gameplay/NativePlaybackStockClockRouter.ObservedInitialization.cs#L78)
3. 前任只有 Fresh source 且从未发布 Clock 时，需要新增一个从未发布过策略的独立 native 准入。消费原 source 的确切退役凭据和目标完成票，同锁核实 Source/GetTime 的已知零在途，发行更高的 source epoch。不合成旧 Clock、旧 policy 或暂停基线。重用 InitialCapture 的初始化图/发证/开放约束，在新七根与 watch 三件套建立后开放，再由第二局实际完成的 Pause 和独立读回建立唯一 Clock。 [InitialCapture 原生约束](../native/RizToolbox.SingleReturnPrototype/SingleReturnInitialCapture.inc) · [Clock 暂停基线](../src/RizToolbox.Adapter/Gameplay/NativePlaybackStockClockRouter.cs#L248)

### 离线测试布局

| Fixture | 必验场景与结果 |
| --- | --- |
| `ProgressControlIsolationFixture.cpp` | A 与 B 的 Progress 是不同根。让现有共享 Start callback 在 B 的 AL=1 前发布候选，随后真实执行 B 的两段及子调用。倒置入场顺序、异类/外来 receiver、目标引用或资源改写、异常退出和跨线程均不能发行完成票。验证官方原调用和 ABI 未改。 |
| `FreshClockOwnedChecks` | 复用 `cross-initialization` 的真实 AL1/AL0 与双 gate 流程，替换该测试目前重用的 Progress。分别使用从未产生 Pause/Clock 的 A 与已经实际 arm、最后确认 1× 的 A。令 GetTime 和 Source 各有一次在途，重试同一票后才允许更高 epoch。验证新组开放之前旧根仍有效，晚到旧清理不能影响已开放的 B。 |
| `RizToolbox.PlaybackStartInitialization.Tests` 与 `RizToolbox.Gameplay.Tests` | 用真实 session/Provider 转接 B 的新 run。B 暂停前只允许原生透传，实际暂停后唯一 Clock 和新的 SDK 代际生效。验证一次 B 的 SetSpeed 确认真实 pitch/Clock，Seek 取同一目标源且保留原有事务前置检查。记录原 hook 数、读回次数、失败时旧票拒绝和最终活根为零。保留现有 `ctor-sdk-crossrun` 作为普通 handoff 回归。 |

离线 fixture 可以验证协议和故障隔离，现场时序仍以官方捕获为准。
