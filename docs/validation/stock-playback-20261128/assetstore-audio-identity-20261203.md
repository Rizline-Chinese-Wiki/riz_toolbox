# 官方音频对象发布与 `ProgressControl.Start` 的身份边界

Steam `25977441` 固定 AMD64 `GameAssembly.dll` 的 SHA-256 为 `853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79`。本次用 pefile 和 Capstone 读取映像，以同版 `dump.cs`（SHA-256 `092cdb96914ccb7af3f31d9d2e703e00dd6ddff63fd559f11ac6b42e6635c1cb`）校对字段和方法。PE 有 228 个导入、386 个导出，导入覆盖文件与加载器、同步、Windows 和 baselib。下列地址均为该 `GameAssembly.dll` 的 RVA。旧版带闭泛型名称的符号只用于定位候选，表中的机器码行为均在固定映像重读。

| 证据 | 符号及 RVA | 可确认的行为 |
|---|---|---|
| E1 | `ProgressControl.<Start>b__25_0` `0x400F60`，`IResourceReference<AudioClip>.get_Resource` 接口分派 `0x400FA3 → 0x2EF0`，`UnityEngine.Object.op_Inequality` `0x1540A40` | 原版 `WaitUntil` 谓词从当前 Progress `+0x30` 取 wrapper，取 `Resource`，判断 Unity 对象不等于 null。`<Start>d__25.MoveNext` `0x404990` 的 state 0 构造并交回该 `WaitUntil`，返回 true，状态置 1。`dump.cs` 98128–98174。 |
| E2 | `AssetRefReference<T>.get_Resource` 的引用类型共享体 `0xB116D0` | 读取 wrapper `+0x10` 的 `assetRef` 和 asset `+0x38` 的 `obj`，不读取 `released`、`IsDone` 或 `IsFailed`。构造体 `0xB11640` 经 `AssetStore.Get<T>` `0x524F60`，在 `0xB116AE` 写 wrapper `+0x10` 并经过 GC 写屏障。`dump.cs` 91387–91422、91706–91712。 |
| E3 | `AssetRef<T>.OnLoaded` `0xB11700`；`AssetRef<T>..ctor` `0xB11BE0` | 异步完成路径在 `0xB11791` 将 async handle 的结果写入 `obj+0x38`，`0xB11798` 执行 GC 写屏障。同步已完成路径内联相同行为，写入及屏障位于 `0xB11D91`、`0xB11D98`。构造体的延后分支在 `0xB11EA2` 起构造完成委托，并通过 `0xB11EFE → 0x42CA0` 注册。两条发布路径均在读出并存入结果前设置 `IsDone+0x48`，先判断 `refCount+0x18` 和 handle 状态，失败状态可置 `IsFailed+0x49`。 |
| E4 | `<Start>d__25.MoveNext` state 1，`0x404AD8 → 0x404AEE → 0x404B01` | state 1 重新读取同一个 Progress 的 `+0x30`，再次经接口 `0x2EF0` 取得当前 `Resource`。谓词和 state 1 都加载接口描述位置 `0x1E46418`，使用 slot 0。返回对象作为参数传给 `AudioSource.set_clip` `0x1511A20`，接收者为同一 Progress 的 `audioSource+0x28`，传入 MethodInfo 为 null。`ProgressControl.OnDestroy` `0x4006D0` 另经 `0x4006E6` 调用同一 setter 清空 Clip。 |
| E5 | `AssetRefReference<T>.Release` `0xB115D0`；`ReleaseResource` 的特化体 `0xED580` 和共享体 `0xB11910` | wrapper release 在 `0xB115E3` 先置 `released+0x18`，递减 asset 的 `refCount+0x18`，降到 1 以下时在 `0xB11622` 调用 `0xED580`。`AssetRef<T>.Release` `0xB11B20` 与 `ReleaseAll` `0xB118C0` 也可到该释放体。可见分支按 key 移除缓存项，未完成时把 `refCount` 置 -1，已完成且满足释放条件时释放 handle，并按 `ClearCacheAfterRelease+0x4A` 决定是否清 Addressables cache。这些体未见将 `obj+0x38` 清零，wrapper release 仍保留原 `assetRef`。 |
| E6 | `AssetStore.ReleaseAndGetNew<T>` 的引用类型实现 `0x525270` | key 匹配时将旧 asset 回写至调用者传入的 out 地址。否则经 `0x524F60` 取新 asset，在 `0x5252EB` 写 out 并调用屏障，再于 `0x525306` 调用 `AssetRef<T>.Release` 释放旧值。本次未确认任何实际调用把该 out 地址指向官方音频 wrapper 的字段。 |

## 下一轮实机应对照的边界

同进程《Gleam》会话的 `LevelControl.Start` 进入时 `Progress.<Clip>` 为空，返回时 wrapper 与 `assetRef` 已存在、`assetRef.obj` 仍为空。随后 carrier 匹配新 RunId，但目标 initializer ordinal 仍为 0。这只确认了上述两个 Start 时点的字段状态。证据见 `59496-full-session.log` 第 249、252、264、266 行。

1. 在 `LevelControl.Start` 正常返回后，验证仍是 Before 锚定的目标 Progress 和 AudioSource。若能在真实 state 0 前取得 wrapper 与 `assetRef`，独立保活两级并验证闭泛型、未释放状态和字段来源。记录 state 0 Before 对应的实际枚举器、目标 Progress 和线程，并验证 state 0 正常返回 true。若首次观测已经进入 state 1，则停止该候选。
2. 在同一枚举器真正的 state 1 Before，使用 state 0 已保留的两级身份重新读 `Progress.<Clip> → assetRef → obj`。只有相同 Progress、AudioSource、wrapper、assetRef，且未释放、完成、未失败、引用仍有效，才独立保活确切非空且 Unity 原生对象仍存活的 `AudioClip`。发布体先写 `IsDone`，释放体可以保留非空 `obj`，两种情况下都须复核完整链。
3. 再在同一原始 state 1 调用内，验证真实 `0x404B01` 的 SetClip 子调用使用同一个 AudioSource 和刚独立取得的 Clip，区分析构时的 `SetClip(null)`。等待原控制流正常返回及现有 readback/handoff 检查通过后才考虑发放播放权限。若必须改动当前要求提前具备 Clip 的登记协议，提前阶段只记录身份和顺序，直到 state 1 Before 才绑定 Clip，仍保留原有权限检查。

尚未实机证明 wrapper 和 `assetRef` 在这首歌的 state 0→1 间连续，或者是哪一条已识别的发布路径填入 Clip。也未穷尽共享泛型特化、内联、反射字段写入、其它 wrapper、Addressables 底层重载和实际回调线程。上述候选不依赖全局发布器拦截，身份或时序核验失败时保守结束。
