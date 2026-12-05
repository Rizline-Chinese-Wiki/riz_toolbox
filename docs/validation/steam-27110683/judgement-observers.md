# Steam 27110683 判定和 Hold 观察入口

本轮范围为两份本地 Steam 游戏映像的调用点对照、RizToolbox 判定模块适配和新版隔离宿主的命令行验证。

## 静态对照

IL2CPP 方法导出和 PE 的异常展开范围分别提供声明及函数边界。对三段原调用者去除直接分支位移和 RIP 相对位移后，逐条指令形状一致。已核对每个调用点附近的参数准备、寄存器和调度分支。另从新版 IL2CPP 可执行段独立扫描到同样的 12 个直接调用，均落在已解码的指令边界。 [逐段哈希及调用点](judgement-call-sites.json)

| 入口 | 25977441 RVA | 27110683 RVA |
| --- | --- | --- |
| GetJudgeControl.GetJudge | `0x3E8030` | `0x3E8160` |
| NormalModeInLevelController.GetJudge | `0x3C0310` | `0x3C0310` |
| CheckHold.MoveNext | `0x402670` | `0x4027A0` |
| StartCoroutine(IEnumerator) 与 Auto 别名 | `0x153D380` | `0x153D4B0` |
| StopAllCoroutines | `0x153D6C0` | `0x153D7F0` |

六个 Stop 请求继续由原有的 FirstInstall 通道提供，不做迟到的替换安装。模块在已映射文件的哈希与适配配置一致后选择声明，并检查 12 个返回地址前的直接调用确实指向当前 GetJudge。运行时协调器只使用当前版本的表。 [六个 Stop 的原函数证据](operation-port.json)

## 验证

Release 编译通过。新增的新版地址断言并入既有调用点测试，保留用例顺序。定向运行 12 个场景，覆盖新旧返回地址互斥、判定原函数返回与六个 Stop 入口的身份和清理。正常构建中原有判定用例清单的固定数量已从 329 校正为实际的 332。整套默认判定回归在已通过 242 项后结束，本轮以最终源码的定向结果验收这批入口改动。

## 隔离实测

Steam 27110683 的隔离进程 PID 23900 用新版 Basic 启动并进入《Pastel Lines》EASY。判定模块约 1.14 秒完成注册，其中六个 Stop 观察器约 0.92 秒。同一局记录到 `tap-hold.timeout-challenge`，实际计分原函数返回后，绑定到谱面线序号 32、音符序号 0 的记录，Miss 从 0 变成 1。该样本覆盖到判定调用及读回。Hold Start、MoveNext 和 Stop 的实际协程调度仍需要单独的场景覆盖。

暂停时用命令行请求跳至 20 游戏秒。此前因缺少判定及 Hold 观察器返回 17，本轮经过该检查后，由 `NativeSeekTargetNativeProfile` 的旧版目标状态指纹检查返回 5。请求在写入前结束，进程以 0 退出。下一处移植点是 Seek 目标状态的真实布局、函数正文及下游配置。 [同局样本和请求回执](judgement-observers-live.json)
