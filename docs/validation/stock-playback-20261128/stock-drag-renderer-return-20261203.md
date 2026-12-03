# 官方 DragRenderer 归池与 Seek 拒绝

2026 年 12 月 3 日，候选 `60e7e613` 在《Pastel Lines》EASY 暂停后请求从 42.361 秒跳到 37.361 秒。Seek 已通过 `LevelControl.Start` 校验，在准备渲染器操作时返回错误 28。拒绝前后，同局进度均为 42.361240569502115 秒。此次复核只读取原版资源、固定函数体和既有实机回执。

## 实机回执

进程 13296 的 `seek-dispatched.json` SHA-256 为 `4a849a0126b833db161b3bc9a12f0fc1bc27ccabfec18b95cfdd61b9f55ebb2f`。回执报告 `NoteRenderer.active=true`，其 `poolIndex=1`，指向所属池的可用列表下标 35（40 项，版本 50）。子对象 `dirty=false`，`targetComponent` 和 prefab 上对应字段均为空。子对象在池 Transform 下，本地位置和缩放为零，旋转为单位四元数。

同一 GameObject 上观察到两个 `TweenInfo`，一个已登记的 TweenManager 的三个队列均未找到这两个对象。此前进程 16168 在同一首曲目也记录到下标 35 的这一类归属矛盾。队列快照没有记录这次借用对应的回调进入、正常返回或物理退出。

## 固定资源与函数体

用 UnityPy 1.24.2 读取原版 `Rizline_Data`。令 `$RizlineDirectory` 指向固定构建的原版安装目录或离线副本，从仓库根运行下列命令。脚本核对文件 SHA-256，并输出结构字段和引用身份。

```powershell
py -3 docs/validation/stock-playback-20261128/verify-stock-drag-renderer.py (Join-Path $RizlineDirectory 'Rizline_Data')
```

| 文件 | SHA-256 | 观察 |
| --- | --- | --- |
| `level6` | `e95ea6ba4b09ade889b087fc91addc7cfa89274b367477927550759d4dd188bc` | `LevelControl` Path ID 188 的 `notePools[1]` 指向 `EasyPool` 198（`pool (1)`），容量 40。其 `easyPoolChild` PPtr 为外部文件 3、Path ID 160。 |
| `sharedassets6.assets` | `f1b0d3f042283db011c4c1f94c34d10d41ae3c494080462b314616f5fb5221e8` | Path ID 160 是 `DragRenderer` GameObject 47 的 `EasyPoolChild`，其 `targetComponent` 为空。GameObject 47 上的 `TweenInfo` 为 149、153，`EventTrigger` 为 184。 |
| `globalgamemanagers.assets` | `0b40ece56a0a01b0aa91d3ccfca44144177bc1507db23b0d6a9e75483112149f` | 解析上述 MonoBehaviour 的 MonoScript 类身份。 |
| `GameAssembly.dll` | `853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79` | `LevelControl.Start` 在 RVA `0x3ec0fc–0x3ec12d` 读取 `notePools` 和计划 `poolIndex`，写入对应的 `NoteRenderer.pool`。 |

原版 `NoteJudgeControl.Update` 在 `0x3fe1b9` 和 `0x3fe3a4` 调用 `NoteInformation.SendRendererEvent(0)`。该方法在 `0x3fcfb2` 读取计划的 `active`，然后向其 `poolChild` 派发 `StartTrigger`。以下引用均是同一 `sharedassets6.assets` 中的 runtime-only 持久监听器。

| 源 | 按序读取到的目标 |
| --- | --- |
| `EasyPoolChild` 160 的唯一 `triggers` 项 | `EventTrigger` 184.`StartEvents`，随后 `EasyPoolChild` 160.`SetDirty` |
| `EventTrigger` 184 的唯一 `triggers` 项 | `TweenInfo` 149.`Play`，随后 `TweenInfo` 153.`Play` |
| `TweenInfo` 153 的完成事件 | `EasyPoolChild` 160.`ReturnToPool` |

两个序列化 Trigger 的 `offset` 都是零。固定 `EventTrigger.StartEvents` 的无延迟分支在 `0x38a68e` 直接调用 UnityEvent，延迟分支在 `0x38a6ad` 启动协程。`TweenInfo` 153 的序列化 `useOnComplete` 已启用，`duration` 为 1；固定 `TweenManager.ExecuteTween` 在 `0x3984ae–0x3984c2` 检查 `useOnComplete` 并调用 `onComplete`。实机未采集这些运行时字段的当时值、该次补间的时长或完成顺序。

`EasyPoolChild.ReturnToPool` 在 `0x3f7cfa` 将自己传给 `EasyPool.ReturnToPool`。池方法根据 `dirty` 进入立即归还或 dirty 列表，后者由 `LateUpdate` 的 Reset 和归池分支处理。这条调用链没有 NoteRenderer 参数，也没有清除其 `active`。普通 `NoteInformation.Disappear` 则在归池调用正常返回后于 `0x3fcf37` 清 `active`，保留原 `poolChild` 引用。当前 Seek 会给所有音符准备 `Disappear`，所以仅放宽检查会让原始方法再次归还已在可用列表中的子对象。[Seek 目标策略](../../../src/RizToolbox.Adapter/Gameplay/NativeSeekTargetStatePlan.Policy.cs)

这些固定引用和代码证明 stock 拖键的特效能形成“子对象已归还、旧计划仍 active”的状态，也解释了实机中容量、组件形状和池布局为何一致。实机仍缺少该子对象某次具体借用的归还回执，不能据此确认此次冲突中所有回调已经退出。

## 最小修复所需的观察

先只记录目标 run 中这个池的借用、触发与归还。通过真实 `GetItem` 返回及 `Appear` 原始退出关联 note、计划、池、子对象和借用序号。再次借用同一对象必须推进序号，并使旧归还凭据失效。对这两个实际 TweenInfo 记录入队及完成事件的原始进入、正常返回和物理退出；将 `EasyPoolChild.ReturnToPool` 的实际接收者关联到同一借用，再核对 `LateUpdate` 后的活动列表成员、完整父级和姿态。仅当现场仍符合精确零 offset、持久连接和已知监听器形态时，先做窄版。其它情况还需要观察 `OffsetTrigger.MoveNext` 和 `EventTrigger.StartEventsEnumerator.MoveNext` 的原始退出，保留未知责任。

拿到归还及完整回调退出凭据后，第一版只处理仍在同池可用列表中的子对象。在 Seek 准备阶段冻结原计划和借用身份，在提交阶段再次核对所有关联后，仅把已证实的旧计划 `active` 从 true 改为 false，保留原 `poolChild` 和池内容。将这次条件写入纳入事务观察与恢复。原来的 `Disappear` 即可处理同音符其它仍有效的计划，其他音符仍由 stock FIFO 获取可用对象。待处理归还、已被别的计划重借、接收者变化和无法证明退出的回调继续拒绝。

回归应覆盖完整归还及回调退出后只清一个旧计划、同音符其它活动计划仍正常归还、其他音符按原 FIFO 获取，以及回调正在返回、存在延迟触发、不同借用序号重用同一地址、重复归还、丢失退出凭据和恢复期间被重新借用。现有回归已覆盖已归池但仍 active 的计划在发送命令前拒绝，也覆盖零队列匹配仍返回 `callbackQuiescence=Unknown`。没有加入生产放行或回收逻辑。[现有拒绝回归](../../../tests/RizToolbox.Judgements.Tests/Renderers/NativeSeekRendererCommandsChecks.Observations.cs)

## NoteRenderer 变体

候选 `9c5dbe91` 的进程 51356 在《Pastel Lines》EASY 首次暂停时，从 20.890112 秒请求跳到 22.890 秒。返回错误 28。拒绝前后，同曲进度均为 20.890112 秒，媒体位置均为 20.958708 秒。`seek-dispatched.json` SHA-256 为 `6ce6dfdaacfe5049fd77a2c3e05e251e176389ae411f1007f449b2016158f815`。

这次冲突为 `poolIndex=0`，可用列表 38 项、下标 37、版本 46。子对象 `dirty=false`，其与 prefab 的 `targetComponent` 均为空，父级为原池 Transform，姿态符合归池状态。同 GameObject 有四个 TweenInfo，已登记管理器的 playing、scheduled、ready 快照各有零个匹配。

在上表同源文件中，`LevelControl` 188 的 `notePools[0]` 是 `EasyPool` 228（名 `pool`），容量 40。其 prefab 为 `sharedassets6.assets` 的 `EasyPoolChild` 142，位于 `NoteRenderer` GameObject 23。子对象唯一 trigger 依次调用同对象的 `EventTrigger` 177.`StartEvents` 和自身 `SetDirty`。两个序列化 Trigger 的 offset 均为零。

| EventTrigger177 的 `Play` 顺序 | TweenInfo Path ID | 目标组件 Path ID | 完成事件 |
| --- | --- | --- | --- |
| 1 | 170 | 83 | 空 |
| 2 | 144 | 129 | 空 |
| 3 | 185 | 134 | 空 |
| 4 | 162 | 130 | `EasyPoolChild` 142.`ReturnToPool` |

四个 Tween 的序列化时长均为 1 秒，延迟均为零。只有 162 启用完成事件，归还监听器为 RuntimeOnly、Void。脚本默认仍检查 pool 1，传 `--pool-index 0` 检查此变体。

显式 Seek 拒绝后的诊断会分别读取实际池 prefab 和实例。只有它们各自匹配所属 pool 的同 GameObject 成员、两个零延迟 trigger、按序 Play 和唯一指向自身的完成归还监听器，才选择该实例观察。已安装完成通道时，实际归还还须与当前借用序号和完成调用栈匹配。实机回执记录的是观察接线之前的冲突，三个空队列不能证明这次借用的四个 Tween 及可能的回调都已退出。Seek 继续拒绝，旧计划状态保持原样。

## Appear 借用关联测量

默认关闭 `Appear` 探针。对照轮不传探针参数并将环境变量保持未设置。通过 Steam 启动测量轮时，将以下参数传给游戏，参数区分大小写。

```powershell
steam.exe -applaunch 2272590 --riztoolbox-probe-renderer-appear
```

从 PowerShell 直接启动并继承当前环境的游戏进程时，也可以用环境变量启用。

```powershell
$env:RIZTOOLBOX_SEEK_RENDERER_APPEAR_PROBE = '1'
```

使用环境变量时，测量结束后在下一次启动前运行 `Remove-Item Env:RIZTOOLBOX_SEEK_RENDERER_APPEAR_PROBE -ErrorAction SilentlyContinue`。每局在建立借用观察窗口时读取设置，原有 `GetItem` 和归还观察在两种设置下均运行。用日志 `Renderer Appear observation attached` 确认首次实际挂接成功。只有已匹配的冲突计划才会在拒绝回执中增加 `rendererPlanBorrowOrdinal`、`rendererBorrowNote` 和 `rendererBorrowPlanSlot`。比较相同谱面、相同操作时点的帧耗时，并核对该序号是否等于这次归还及 Tween 完成的序号。该回执仍保留 `callbackQuiescence=Unknown` 和 Seek 拒绝。

## 首次 Seek 前的 ExecuteTween 测量

在单独的测试进程中同时开启两个探针。只传 `--riztoolbox-probe-renderer-appear` 可继续做 Appear 的对照轮。

```powershell
steam.exe -applaunch 2272590 --riztoolbox-probe-renderer-appear --riztoolbox-probe-renderer-execute
```

通过继承环境启动时，可在 Appear 的环境变量之外设置 `RIZTOOLBOX_SEEK_RENDERER_EXECUTE_PROBE=1`。首次 Seek 可读取同一次借用的 `tweenExecuteReturnedBorrowOrdinal`、实际 `tweenExecuteManager`、原调用序号和完成回调返回位置。原版 `0x3984c2` 的完成调用正常返回后，`0x3984c7` 才给同一个 Tween 写入 `isOver`。探针要求完成回调内仍为 false、已核对的同一原调用正常退出后变为 true，然后才读取实际执行管理器的三个队列。管理器退订时仍能读取该管理器保留的队列。所有 sibling 曾使用过的管理器、迟发任务及动态监听器仍需独立跟踪，`callbackQuiescence` 保持 `Unknown`，Seek 继续拒绝。启用 Execute 探针的进程会保留托管运输层，退出该测试进程后再运行对照轮。

## 同一 renderer 的播放、管理器与监听器

用上表 SHA-256 固定的 PE 映像，检查 `TweenManager.Awake` RVA `0x396d45–0x396e2d` 对 `AddTween` 的处理。从 RVA `0x1e5b8b8` 的 RIP 相对元数据槽找到类指针。类对象 `+0xb8` 存放静态字段区的指针，`AddTween` 位于该字段区 `+0`。首次 `Awake` 通过 `0x396d88` 保留自己的 GameObject，并在 `0x396dbf` 发布一个绑定该实例的 `Action<TweenInfo>`。当槽已有值时，`0x396e2d` 销毁新 GameObject。`Initialize` 的 `0x39861c–0x39862e` 只在槽为空时创建组件。检查 PE 可执行段引用时，槽的其它引用位于 `TweenInfo.Play`，其中 `0x395f03` 调用当前登记的 delegate。单一 stock 登记可以在当前实例上逐项核对。

`AddTweenToWaitingList` 的 `0x396c21` 读取真实 `isOver`，为 false 时可以正常返回且无新入队。真正接收并具有零 delay 的调用通过 `0x396cbe–0x396cdb` 向 ready 栈发布。序列化 Play 的顺序、相同 duration 和第四个 Tween 的完成回执都无法确定其它三个是否实际入队。两种 prefab 的 EventTrigger 五个序列化自动触发和拒绝条件均为 false，全部 sibling 的 `caMessage` 为空。随附脚本一并输出这些原版资产字段。

双探针已证实原始 Execute 退出后，可以在同一冲突上配对读取当前回调条件。检查实际管理器仍为唯一直接绑定的登记叶、每个 sibling 的 `isOver` 和三种队列、实际 prefab 和实例的两个 Trigger 与所有 Tween 事件。每个 UnityEvent 的 runtime 列表须为空，已生成的 persistent 缓存须逐项指向确切 stock 对象和方法。直接调用还核对 MethodInfo、目标地址、`method_ptr`、`invoke_impl` 和 `method_code`。

Unity 2022.3 的 `DirtyPersistentCalls` 清除 persistent 缓存，将 executing 换成当时 runtime 的副本，然后设置 `m_CallsDirty`。因此空冷缓存可伴随 `m_NeedsUpdate=false`。追加 persistent 条目只把 `m_NeedsUpdate` 置真；`PrepareInvoke` 才清空并按 persistent、runtime 的顺序重新填充 executing。当前 runtime 为空时，待更新的 executing 只接受空或当前已核对 persistent 叶的有序前缀。无需更新的 executing 须完全匹配。回执对首个失配输出 prefab 或实例、固定事件字段、实际四个 count、两脏位和失配条件。当前快照仍无法证明早先的 runtime listener 是否已移除，或先前非零 offset 的协程是否仍待执行。[Unity 2022.3 参考源码](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Runtime/Export/UnityEvent/UnityEvent.cs) · [固定映像对应 RVA](../foundation-listener-mutation-20261024/research.md)

Unity 也可在生成时跳过无法解析或不满足 RuntimeOnly 的 listener。这时 `m_CallsDirty=false` 但生成数少于序列化数，回执为 `MaterializedPersistentCountMismatch`。该条件只说明确切 stock 叶尚未证实，不能据此认定存在第三方 listener。

### 同一次借用的原始 StartEvents

给双探针测试进程另传 `--riztoolbox-probe-renderer-triggers`。首个显式 Seek 在取得同次真实借用及归还回执后，可额外报告 `rendererStartEventsInlineBorrowOrdinal`。观察复用已安装的 UnityEvent 调用通道。它把原版 StartEvents 内部实际直接 Invoke 的两个事件身份与其原始物理父调用配对，要求两层正常返回及借用未变。原版函数体和两个调用点在固定 GameAssembly 上分别核对。重借、迟发的同事件调用、其它紧邻父调用或源撤回都会取消旧证据。

固定原版 `EventTrigger.StartEvents` 的 `0x38a677` 分支让该 Trigger 的直接 Invoke `0x38a68e` 与协程派发 `0x38a6ad` 互斥。较外层的 `EasyPoolChild.StartTrigger` 则不同。它可以先在 `0x3f7df6` 启动协程，随后仍执行 `0x3f7e27` 的直接 Invoke。这个外层 Caller 只可作为当前物理父调用证明。拥有实际事件身份也无法代替实际 executing 列表的 listener 归属。

三探针测试复用 Judgement 已安装的 `MonoBehaviour.StartCoroutine(IEnumerator)` 观察通道。原始调用 `0x3f7df6` 的返回点 `0x3f7dfb` 和实际 child 一起归属。观察在本 run 的首个真实借用前就绪，并对包括借用前在内的同 child 派发尝试保留否决。只有确切 child 的首次借用、直接事件正常返回及实际归池，且原生进入、退出和托管观察计数相符、活动归零，才可输出 `rendererStartTriggerNoOffsetBorrowOrdinal`。重借、热挂、通道或轮次撤回、已观察到的迟发与关联 worker 都无法获得这份证据。该字段只描述此观察窗内的外层 StartTrigger，无法排除观察窗前发起的协程。

为了封闭本次借用的责任，还需在真实 Invoke 中核对生效列表，记录每个 Play 的真实 AddTween 子调用，对成功入队核对 ready 栈发布，对 no-op 核对被复用的已有责任或拒绝。原始触发返回后到 Seek 前若再收到同一 child 的触发、listener 变更或入队，旧证据需要撤销或更新。当前的原始 StartEvents 观察不签发 Seek 权限。
