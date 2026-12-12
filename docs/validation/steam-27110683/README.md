# Steam build 27110683 适配记录

截至 2026-12-05，Runtime 和 Basic 预览包已按 Steam build 27110683 构建。Basic 在隔离副本中通过实际游戏首帧及《Pastel Lines》EASY 开局和结算。首次观察到首帧完成约为启动后 35 秒，当时离线回归也在运行。暂停恢复、变速和 Seek 仍待验证。

## 两版游戏的差异

通过 Steam 客户端把 Windows depot 2272591 的 manifest `1309409353330472095` 下载到独立目录。逐个核对了全部 1,119 份文件的清单 SHA-1。原安装为 build 25977441，对应 manifest `6657457599936713317`。新版增加 58 个条目、修改 7 个、移除 3 个。引擎 `UnityPlayer.dll` 和启动程序 `Rizline.exe` 的内容一致。

| 新版文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| GameAssembly.dll | 35,147,264 | `426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba` |
| 磁盘上的 global-metadata.dat | 8,911,148 | `2845f071c9e1f6d9bba33a2d1521ac09637b9f4c4be1c3291d5429040ffae1b3` |

在单独的进程初始化正版 DLL 的 IL2CPP 元数据，导出 9,243 个类和 71,578 项带地址的方法记录。以声明类型、签名、地址和 PE 的函数表对照两版，18 个重点签名中有 15 个函数正文发生变化，1 个移位后正文相同，另 2 个与其他声明共享入口且其正文也发生变化。

| 方法 | 25977441 RVA | 27110683 RVA | 观察 |
| --- | --- | --- | --- |
| GameManager.Update | `0x36F030` | `0x36F030` | 地址相同，正文变化 |
| MUGMusicPlayer.GetTime | `0x3FBB10` | `0x3FBC40` | 地址和正文均变化 |
| ProgressControl.Update | `0x400FE0` | `0x401110` | 新版直接调用 GetTime 的位置为 `0x401348` |
| ProgressControl.Play | `0x400700` | `0x400830` | 地址变化，正文相同 |
| NormalModeInLevelController.GetJudge | `0x3C0310` | `0x3C0310` | 地址相同，正文变化 |

## 判定与事件入口

新版隔离副本已装上判定和 Hold 观察器，捕捉到一次原版判定返回与 Miss 计数变化。20 秒跳转已通过观察器检查，接下来需适配目标状态。 [适配及实测](judgement-observers.md)

旧版首次安装表中的 26 个操作均已定位到新版完整主函数区间。21 个入口移动了 304 字节，其余 5 个留在原址。26 个主函数的原始正文字节都发生了变化。按方法名和签名定位了 25 个入口；余下一个通过 `TweenInfo.onTween` 字段在新版 IL2CPP 中解析封闭泛型 `UnityEvent<Single>.Invoke`，位置为 `0xBC1120`。其三个相邻异常展开区间均指回同一主函数。

无参数 `UnityEvent.Invoke` 中也已核对原版派发中段、三个监听器调用及返回位置。两处直接调用都指向新版元数据对应的 `InvokableCall.Invoke`。报告可供生成和复核新版原生配置，现场对象归属、代码修改、原函数调用和恢复仍需另行验证。[逐项地址、函数体摘要及监听器](operation-port.json)

22 段 Tween 源代码均留在原址。其中 9 段字节相同，13 段只有直接跳转或调用的相对位移改变。五张跳转表共 80 项，均落在指令边界。另有 7 段 `UnityEvent<Single>` 代码整体移动 304 字节，字节相同。两处间接调用的槽位一致，实际调用的对象需要运行时核对。[逐段对照](tween-span-port.json)

## 时钟回归

SDK 在新版的独立映射上通过 10 项检查，在旧版通过 9 项。覆盖五段函数正文、调用位移被改动、原字节恢复和映像卸载。未知映像被拒绝。两版磁盘检查各通过 8 项。旧版原有的独立映射检查通过 7 项，五种已挂载状态另通过 54 项。以上检查均未在新版游戏内运行插件。

新版只读配置已接入正常的 `ReadClock` 和 `ReadMapping` 后端。它为 `nowTime` 标注谱面坐标，为 `nowRealTime`、`nowSyncedTime` 标注秒，并可读取播放进度、偏移和谱面延迟。独立进程用两版实际 IL2CPP 元数据核对了字段、继承关系和方法地址，快照值及异常路径使用受控游戏对象验证。新版谱面坐标与秒之间的转换、变速及 Seek 仍受限。

## 安装与宿主

运行 `./scripts/Install.ps1 -GameDirectory $game -CheckCompatibility` 可查看游戏 DLL 的 Steam build ID 及支持状态。27110683 的普通宿主状态为 `requires-matched-preview`，需给安装器指定构建出的新版发行目录。旧 V5 候选包依旧只接受自己的游戏指纹。

在独立进程中，Loader 按新版 DLL 指纹选中了宿主配置。六个基础类型和 `GameManager.Update` 的无参数实例方法签名通过元数据校验。在缺少原生预初始化组件时，宿主报告 `AwaitingTransport`，收到的 Unity 帧数为零。Loader 和 Runtime 回归分别通过 35 和 401 项。

Windows 原生校验工具使用同一只读文件的磁盘视图与不可执行映射，核对了 26 个函数的正文和展开记录、3 个链式展开区间和 29 个 Tween 区间。真实旧版和另一份同尺寸输入均被拒绝。JudgeContext 保留原有 88 个导出，检查过程中的发布状态和写入计数均为零。维护者可用 `scripts/Test-FirstInstallCandidateMapped.ps1` 复核。

Steam 更新当晚加载旧包的游戏进程没有当前宿主记录。新版原生和托管组件成套构建后，在隔离副本分别验证了 28 份原函数记录、64 次原生写入及两版托管消费者。真实游戏 PID 52036 报告 `Ready` 和 `FirstTickReturned`，首帧序号为 1。隔离安装的 21 个发行文件逐项与清单一致，四个原版程序及元数据文件的 SHA-256 未变。用 `-CheckCompatibility -IncludeRunningHost` 可检查实际运行的游戏。

新版实机安装了输入及结算的观察器。读取到曲库和最好成绩各 471 项，快捷面板注册了 F8。命令行探针经过标题、主菜单和选曲页，在同一局观察到 `RunStarted`、原生 `ControllerOver` 返回及 `RunEnded`。实机已验证进结算，F8 的实体按键及主题操作仍待核对。[同局证据](official-play-evidence.json)

新版导航已按 IL2CPP 的声明签名和映射代码更新。输入系统的 callback 入口为 `0x12FEEA0`。原 `ControllerOver` 仍在 `0x3BEA60`，返回类型与调用结构相同。官方开局探针使用原版 `Button.OnPointerClick`；它以左键参数进入已安装观察器的 `Button.Press`。标题、选曲和开局过程仍检查当前场景、对象归属、谱面以及触摸锁。

这局中段最近 2,048 次宿主更新的到达间隔，中位数为 16.66 ms，P99 为 17.56 ms。从启动到该次采样，最长间隔为 576.29 ms，快捷面板单次回调最长 552.79 ms。最长值覆盖会话前段，分位数取最近窗口。同期另有离线回归在运行，已观测到的延迟仍需用独立的前台对照复测。这些是宿主更新时间，显示器实际呈现和暂停恢复暂未测得。

## 复核

### 播放安装回执

托管层现在按实际加载的游戏文件指纹核对 FirstInstall 私有回执。对 27110683 分别使用原生验证组件和 R7 Basic 中的组件，两次都通过 28 份原函数、64 条可执行区间、展开边界和托管传输的校验。25977441 配套组件也通过同一检查。测试逐次核对了另一个版本的回执拒绝、原文合成和外部写入导致的永久失效。

以上检查在独立进程中映射游戏文件副本，写入仅发生在测试进程的内存中。Unity 更新帧数为零。高级播放仍需完成新版源组安装、真实 DSP 调度、变速与跳转。[输入指纹与结果](playback-membership-evidence.json)

`RizToolbox.Runtime.Tests.dll --first-install-mapped-host <GameAssembly.dll> <dobby.dll>` 可复核这批结果。把对应版本的 `RizToolbox.JudgeContext.dll` 放在测试程序旁，使用独立目录中的游戏 DLL。

### 联合播放源组

新版的 20 段游戏原始函数由托管验证和安装器共用一份配置，包含 626 字节的 GetTime 和两个共享尾跳的 Progress setter。恢复播放同时核对 `ProgressControl.Update` 的完整原文及 `0x401423` 返回地址。配套 UnityPlayer 提供三条下层原生入口。

测试在隔离进程映射两份真实 DLL，使用受控的 IL2CPP 声明和实际 Dobby 执行联合安装。23 个入口共享同一 FirstInstall 成员，读回独立原函数、固定时钟调用点和下层音频入口，随后撤销整组授权。实际 DSP 调度、Fresh 对象交接和游戏中的变速与跳转仍待验证。[输入指纹与结果](source-group-evidence.json)

`RizToolbox.Gameplay.Tests.dll --mapped-steam-playback-source-group-checks <isolated-game-dir> <dobby.dll> <single-return.dll> <playback-source.dll>` 可复核。测试程序旁需放置 27110683 对应的 `RizToolbox.JudgeContext.dll`。

### 正式时钟控制

控制配置按已加载的映像指纹选取新版 GetTime、ProgressControl.Update、时间换算函数和 ChartDelay。GetTime 的空 MethodInfo 只允许来自该配置的固定返回地址。新版联合测试接受 `0x40134d`，拒绝旧版 `0x40121d`、相邻地址及其他 MethodInfo。

同一组的原生时钟从暂停基线发布倍率 1，提交倍率 2，再恢复倍率 1，三次分别读回修订号 1、2、3。撤销时钟授权后，物理组继续有效，随后才撤销整组。独立元数据测试也核对了新版实际 IL2CPP 声明。这组验证使用受控的暂停基线，实际 DSP 开播、播放源交接和实机变速仍待验证。[测试结果](clock-control-evidence.json)

### 音频源的 DSP 读取

实际音频源从当前播放源组取得 `AudioSettings.get_dspTime` 凭据，新版入口为 `0x1511700`。调用前后核对声明、包装函数、缓存及 Unity 注册与原生函数。缓存只允许初始空指针或登记的原生入口 `0x1d4560`。

新版使用真实 IL2CPP 声明和确切双映像验证。旧版使用受控声明和确切双映像。两版均拒绝错误缓存、改写的包装或 Unity 跳板和改写的注册槽。23 入口联合测试还检查了其他 IL2CPP Runtime 和组撤销后的读取拒绝。独立测试未调用 Unity 的 DSP getter 或执行实际 PlayScheduled 调度。[测试结果](dsp-clock-evidence.json)

### 官方播放宿主准备

Controls 首次请求发起文件校验和分步安装。新版安装以加载的 GameAssembly 指纹为准，并核对发行配置、文件和 FirstInstall 回执。官方换曲观测使用新版 `LevelControl.Start` 的实际入口 `0x3ea6b0`，安装前检查该文件和 10,644 字节的完整函数原文。

在隔离映射测试中，宿主经过文件检查和运行时准备，装上 Start 观察器，进入等待实际开局的状态。GetTime 原函数可验证，测试关闭宿主后整组授权撤销。这个入口使用测试元数据，实际声明另由独立 IL2CPP 进程核对。实际歌曲和音频调度需要实机复核。[测试结果](official-host-evidence.json)

运行 `RizToolbox.Gameplay.Tests.dll --mapped-steam-playback-host-checks <isolated-game-dir> <dobby.dll> <single-return.dll> <playback-source.dll>` 可复核。在测试程序旁放置对应构建的 `RizToolbox.JudgeContext.dll` 和两份播放组件。

### 官方谱同局实测

新版候选包在独立 Steam 副本通过首帧，装好播放组后用命令行启动《Pastel Lines》EASY。同一局实际进入暂停，倍率事务确认 `0.75×`，随后观察到恢复。恢复后的两次采样共享修订号 3，媒体时间增量除以源 DSP 时间增量为 `0.74999962`。该局结束类型为失败，结算与原开局关联。测试结束后正常关闭了副本。

此轮使用 Developer 日志和标准帧校验。最长宿主更新到达间隔为 7.21 秒。首次暂停后的时钟准备、激活、发布分别耗时约 4.74、3.75、1.95 秒。变速事务的准备和提交分别耗时约 3.06、3.18 秒。这些是当前测试进程的宿主计时。单次 PlayScheduled 原始参数、重播和 Seek 仍待实机验证。[同局回执与计时](official-controls-evidence.json)

### 开局音频源准备时间

首次准入与暂存前的对象检查共享同一轮整组校验。暂存原生观察器前后仍校验原生组和当前对象。接管时先核对同一已领取的原生凭据和七个对象，生产者继续检查固定调用地址，借出句柄前完成整组校验。

两次均用隔离 Steam 27110683、副本的 Developer 日志与标准帧校验，以及《Pastel Lines》EASY。以下时间为两次独立实测中各阶段日志的合计。

| 阶段 | 整映像校验次数 | 阶段耗时 |
| --- | --- | --- |
| 初次捕获 | 194 → 166 | 2.67 → 2.03 秒 |
| 领取并接管 | 251 → 204 | 3.51 → 2.77 秒 |
| 合计 | 445 → 370 | 6.18 → 4.80 秒 |

新版在同一 RunId 通过真实开局、暂停、0.75 倍速、恢复及失败结算。恢复后的两点共享时钟修订 3，媒体时间与源 DSP 时间的增量比为 0.74999999。进程退出码为 0。最长宿主更新间隔仍为 6.86 秒，首暂停准备为 4.28 秒，变速准备和提交各约 2.83 与 3.08 秒。实际显示帧及 PlayScheduled 原始参数尚待采集。[逐阶段计时与同局回执](fresh-source-audit-comparison.json)

Release 解决方案 0 错误。Game 93/93、Runtime 401/401、Gameplay 297/297，Fresh 握手与读取责任夹具 37/37。

### 首次暂停与恢复调度

第一次暂停准备时，注册时钟会话前只比对当前回执的身份。读取暂停基线时校验对象和原生调用边界，签发原生时钟票据前再确认该回执仍属于当前会话。激活前后分别读取真实暂停位置、倍率和音频长度。

在隔离 Steam 27110683 的《Pastel Lines》EASY 实测中，首次暂停的时钟准备耗时从 4.28 秒降到 3.27 秒。激活和发布耗时 3.66 秒、1.83 秒，最长宿主更新间隔 6.15 秒。两次为独立实测，开启 Developer 日志，计时来自宿主更新。

同一局设为 0.75 倍速后恢复。已完成的原版 Resume 回执记录其 PlayScheduled 参数位模式 0x405ade098ead65b8，对应 DSP 起点 107.46933333333334 秒。同一源的两次修订 3 采样均与该起点、媒体锚点和倍率吻合。该局进入失败结算，隔离进程正常退出。Replay 与 Seek 仍待实机验证。[调度参数、读回与计时](first-pause-and-resume-schedule.json)

Release 构建 0 错误。Game、Runtime、Gameplay 和 Fresh 读取责任合计 828 项通过，另有 42 项时钟夹具检查覆盖正常准备、采样中失去当前局、分步激活与发布前换局。

### 首次暂停激活耗时

构造首个时钟只保存当前局的暂停基线。尝试激活时校验暂存票据，在原生激活前后分别核对同一暂停样本，最后读回原生发布和会话身份。Fresh 路径使用此处的激活回执，旧的交接路径在绑定完成后仍单独检查。

在 Steam 27110683 的《Pastel Lines》EASY 隔离对照中，首次暂停激活的整映像校验从 112 次降到 56 次，阶段耗时从 3.66 秒降到 2.19 秒。这两次是独立的 Developer 探针实测。八个原生夹具场景共通过 105 项检查，覆盖暂存后换局、原位置恢复后重试，以及激活后读回位置改变时撤回发布。[实测与夹具回执](first-pause-arm-comparison.json)

本轮同局通过 Pause、0.75 倍速、带原始 DSP 参数的 Resume、两次持续读回与结算。最长宿主更新间隔为 10.77 秒，发生在标题阶段。该帧的播放维护用时 10.58 秒，其中组成员预检开始到第一个音频入口预检用时 9.44 秒，前一次同谱运行该段为 56 毫秒。这段目前只定位到初始化范围。首暂停准备为 3.43 秒，发布为 1.89 秒，SetSpeed 准备和提交为 2.95 和 3.22 秒。

Release 解决方案 0 错误。Game、Runtime、Gameplay 及上述时钟夹具共 896 项通过。

### 标题页分步预检

标题预检使用连续的宿主更新完成参考成员、GetTime 入口、原生音频组件和播放器入口检查。地址先保留，随后分别准备成员。首次完整映像校验和原生 Prepare、Commit、Arm 仍在成员齐备之后执行。取消时保持原版入口，已保留的安装状态关闭。

Steam 27110683 隔离副本再次完成《Pastel Lines》EASY 首帧、开局、Pause、0.75 倍速、带原始 DSP 参数的 Resume 和同一局失败结算。首轮在首帧前正常退出，重试通过。新日志记录参考成员 39.9 ms、GetTime 7.3 ms、音频组件 14.2 ms，其中 NativeLibrary.Load 为 3.7 ms。本次未复现此前 9.44 秒的成员预检停顿，尚未定位偶发长帧的具体来源。全程最长宿主更新间隔为 6.22 秒，SetSpeed 准备和提交约 2.24 和 3.09 秒。

Release 0 错误，Game、Runtime、Gameplay、AudioContent 和六个受控源组场景合计 2062 项通过。自制谱先用共享入口的四个场景均通过。重试用例增加独立的消费者配置帧，验证原生激活后仍需下一帧才发布给宿主。[分段日志与验证回执](title-member-preflight.json)

### 恢复后的再次暂停识别

从安装的 `27110683` 读取三处原版直接调用。三处返回地址保持原值，目标均移到 `ProgressControl.Play` 的 `0x400830`。再次暂停诊断按当前映像指纹选择目标，与恢复倒计时识别共用地址选择。

| 触发条件 | 返回 RVA | 27110683 CALL 字节 |
| --- | --- | --- |
| 应用失焦 | `0x3c2422` | `e8 0e e4 03 00` |
| 松开暂停操作 | `0x3c4302` | `e8 2e c5 03 00` |
| 触摸滑动 | `0x3c46cf` | `e8 61 c1 03 00` |

回归覆盖两套固定映像、混用目标、未知映像、改写指令、接收者变化及真实暂停状态边沿。诊断记录只在观察到同一接收者的实际暂停时才可用于说明原因。

Release 解决方案构建通过，游戏适配检查 93/93。该轮覆盖磁盘调用指令与受控状态边沿，未在游戏内逐个触发三种再次暂停。

### 版本与发行包

将变量设为两个版本的正版游戏目录、各自导出的 IL2CPP 文件目录及一个独立的结果目录。操作入口检查会在自己的进程中初始化新版 IL2CPP，读取闭合泛型的元数据。其余命令只读取磁盘文件。

```powershell
python scripts/diagnostics/compare_il2cpp_methods.py --old-dump "$oldDump/dump.cs" --old-game-assembly "$old/GameAssembly.dll" --new-dump "$newDump/dump.cs" --new-game-assembly "$new/GameAssembly.dll" --output-json "$evidence/methods.json"
python scripts/diagnostics/inspect_stock_operation_port.py --old-assembly "$old/GameAssembly.dll" --new-game $new --old-script "$oldDump/script.json" --new-script "$newDump/script.json" --output-json "$evidence/operations.json"
python scripts/diagnostics/inspect_tween_span_port.py --old-assembly "$old/GameAssembly.dll" --new-assembly "$new/GameAssembly.dll" --operation-port "$evidence/operations.json" --old-script "$oldDump/script.json" --new-script "$newDump/script.json" --output-json "$evidence/tween.json"
./scripts/Test-GameplayClockCodeProfile.ps1 -ReadOnlyGameAssemblyPath "$new/GameAssembly.dll" -OutputDirectory "$evidence/clock"
```

普通预览包的本地构建及安装示例如下。安装路径应指向 Steam build 27110683。

```powershell
./scripts/Build.ps1 -Steam27110683GameAssembly "$new/GameAssembly.dll" -DistributionOutputDirectory $preview -PackageKind Runtime,Basic -SkipTests
./scripts/Install.ps1 -GameDirectory $new -DistributionDirectory "$preview/basic"
```

## 暂停变速的重复校验

变速准备由事务中的音频参与者核对暂停基线。私有音高写入者在完整读取暂停状态后进入原生写入，继续验证同一局、同一音源和连续写入回执。受控原生夹具的单次变速由 837 次时钟校验降至 749 次，音高仍只写入一次。15 个原生场景的 850 项检查通过，覆盖同值或往返的外部写入、读回失败恢复和授权撤销。Game、Runtime、Gameplay 共 791 项检查通过。

Steam 27110683 的隔离副本同一局通过《Pastel Lines》EASY 首帧、开局、暂停、0.75 倍速、恢复和结算。恢复起点来自原生 PlayScheduled，两个同修订的实际媒体位置均与该时刻和倍率吻合。变速准备 2.69 秒、提交 3.09 秒、确认 0.78 秒，最长宿主更新间隔 6.66 秒。相比前一轮 6.22 秒，本轮未观测到实机长帧改善。标题最后的入口提交及启用校验占同一帧 3.89 秒。计时来自 Developer 探针。 [夹具对照及同局实测](rate-validation-boundaries.json)

## Seek 目标状态配置

Steam 27110683 的目标配置沿用 74 个对照一致的 IL2CPP 字段与两处常量。五段原函数完整解码，去除分支和 RIP 相对位移后指令形状与旧版一致。正式读取按映像选择当前 RVA 与完整正文摘要。LevelControl.Start 已挂接时，经同一 broker 验证实际入口、跳板和重构的原函数。

两版各通过 49 项独立映像检查。实机同一局的 20 游戏秒请求经过目标状态配置，停在 Hold 的旧版指纹。新版封闭 `List<InLevel.NoteInformation>` 的 Clear 和 Add 已用实际 IL2CPP 元数据定位，五段关联正文已有离线对照。 [配置、测试与实机回执](seek-target-profile.json)

## Hold 封闭列表

新版实际 IL2CPP 声明确认 `holdNotes` 与 `runningHoldNotes` 共享同一个 `List<InLevel.NoteInformation>`。Clear 位于 `0x980220`、槽 22，Add 位于 `0x9d7840`、槽 11。原生清空、添加、扩容和清数组的五段正文按游戏指纹选择，真实旧映像仍通过原来的 Clear 复核。

Steam 27110683 隔离进程通过首帧和《Pastel Lines》EASY 开局。暂停后的 20 游戏秒 Seek 已通过新版列表构造与校验，停在 Hold 几何配置的旧映像检查，未进入写入。 [列表、正文和同局回执](seek-hold-list.json)

## Hold 几何配置

Steam 27110683 按完整映像指纹选用新版 28 段函数和六处常量。精确方法声明及完整指令形状与旧版对应，65 个字段的类型、偏移和静态标记由实际 IL2CPP 元数据核对。

隔离副本通过首帧、官方《Pastel Lines》EASY 开局及同局暂停。20 游戏秒 Seek 经过 Hold 几何校验，在渲染配置的旧版映像检查处拒绝，尚未进入实际状态写入。单次准备耗时 14.44 秒，隔离进程正常退出。 [几何配置与同局回执](seek-hold-geometry.json)

## 渲染配置与观察入口

新版渲染配置覆盖 28 段命名正文、5 段共享辅助正文和 25 个实际 IL2CPP 字段。FirstInstall 的 Invoke 与协程 Start 沿各自拥有的安装记录重构原像。映射旧版和新版，各验证 132 项，包括借出、归还和 Appear 的 Dobby 安装、原正文重构、重复绑定与改写拒绝。夹具没有调用游戏方法。

同一 Basic 安装首次在 Unity 首帧前正常退出。第二次通过首帧、官方《Pastel Lines》EASY 开局和同局暂停。20 游戏秒 Seek 经过渲染配置，13.76 秒后在 Canvas 源映像检查处拒绝，未进入写入。此回执尚未覆盖可选渲染回调实际触发和恢复。 [正文、定向检查及同局回执](seek-renderer-profile.json)

## Canvas 源和位置配置

新版 Canvas 源与 Hold 几何共用七段正文，位置配置共用三段 Transform 包装。五处实际常量引用保留同一地址，31 个字段通过实际 IL2CPP 元数据检查。Canvas 源和位置的离线回归各通过 16 项。

Steam 隔离副本通过首帧、官方《Pastel Lines》EASY 开局和同局暂停。20 游戏秒 Seek 经过两份 Canvas 配置，15.87 秒后停在线与判定环的旧版映像检查。此次仍在准备阶段，隔离进程正常退出。 [Canvas 正文与同局回执](seek-canvas-profiles.json)

## 线、判定环及音符可见性配置

新版使用 10 段线与判定环正文、32 个实际字段以及新版 SetPositions 和 ActiveNotes。相同的运行时签名检查贯穿 SetPositions 准备与调用，实际元数据确认新版两参入口、数组秩和 Vector3 元素宽度。定向 SetPositions 9/9，线与判定环 3/3。

隔离副本通过首帧、官方《Pastel Lines》EASY 开局和暂停。20 游戏秒 Seek 经过这些配置和目标计划，停在 Hold 的 CheckHold 入口校验。没有进入提交，进程正常退出。该次准备耗时 37.29 秒，探针计入约 4.85 GB 累计托管分配。 [正文、元数据、回执及计时](seek-line-visibility.json)

## Hold 协程准备

新版固定了 CheckHold 的完整正文、原版 MoveNext 及 StartCoroutine 的还原校验，并对齐 FirstInstall 的 StopAllCoroutines。实际 IL2CPP 确认四个方法声明及八个迭代器字段，10 项受控 Hold epoch 用例通过。

同曲的 20 游戏秒请求经过 Hold 协程准备，后续停在 Hold 几何取得线段末端 Transform 时。五次主线程采样依次覆盖时钟、渲染、谱面图和端点验证。准备耗时 155.13 秒，累计托管分配约 35.67 GB。没有进入 Seek 提交，隔离进程正常退出。 [协程映像、同局回执和采样](seek-hold-epoch.json)

## 同画布 Hold 的实际跳转与恢复

同画布线使用原版 LevelControl.Start 的谱面点算法计算 Hold 头部局部坐标。跨画布线仍要求实际的末端 Transform。新版 32 条初始化指令和 3 处常量经过核对。同画布、跨画布、非单位父变换和逆序恢复共通过 4 项定向检查。

隔离 Steam 27110683 在《Pastel Lines》EASY 的同一局暂停后请求跳至 20 游戏秒。请求经过同画布几何并进入提交，随后音频、进度及倍率的联合读回发生冲突。五个参与者的原状态全部得到独立读回，原 Hold 迭代器重新调度，游戏状态仍处基线且时钟尚未发布。隔离进程正常退出。

Developer 探针记录准备 264.31 秒、提交 76.05 秒、恢复 50.38 秒和恢复读回 63.39 秒。准备期间累计托管分配 49.93 GB。七组主线程采样覆盖谱面转换、Canvas、端点、Hold 和时钟验证。主安装与隔离副本的四个游戏文件指纹一致，Steam 本体仍为 27110683，普通安装需对应预览包，V5 尚未支持此版本。 [同局回执、兼容性与采样](seek-same-canvas-hold.json)

## 渲染完成回调的映像选择

Steam 27110683 隔离副本在同一局暂停后再次请求 20 游戏秒。一个活动渲染计划引用的子对象已被归还到池中。回执记录一次借出和随后一次归还。观察器尝试采用新版 FirstInstall 目标，但方法解析器拒绝了新版 UnityEvent.Invoke 地址。该次准备耗时 26.04 秒，未进入提交，进程正常退出。 [修复前的实际回执](seek-renderer-void-refusal.json)

两处渲染完成观察均按已验证的 FirstInstall 映像解析实际 UnityEvent.Invoke，27110683 入口为 0x1564410。解析仍要求相同的实际声明类、MethodInfo、无参实例 void ABI 和可执行地址，broker 再核对安装收据中的实际目标。Runtime 402/402，其中新增检查覆盖新版声明、映像匹配与旧身份拒绝。

修复后同谱实测在同一个借出序号上捕捉到了原版完成和归还。准备阶段仍发现活动计划引用已归还池中的子对象，回调在未来是否可能再次触发尚未证实。此次准备耗时 25.84 秒，未进入提交，隔离进程正常退出。 [修复后的回执](seek-renderer-void-observation.json)

## 池中子对象的回调清单

已归还的活动子对象在回调清单的实例 Trigger 第 1 槽遇到 SetDirty 旧地址。读取器改为使用当前渲染配置的 SetDirty 和 ReturnToPool，StartEvents 与 TweenInfo.Play 继续核对新版仍相同的入口。两项相关渲染夹具通过。

新版同谱探针同时捕捉了同次借出的 Appear、原版 Tween 执行、无延迟启动触发、完成和归还。它独立读出预制体与实例各 14 个事件，回执为 VerifiedPaired。当前管理器没有匹配的排队任务，四个关联 Tween 已结束。未来回调静止性仍未证实，活动计划引用池中子对象的请求仍在写入前拒绝。 [旧地址拒绝及新版事件回执](seek-renderer-listener-inventory.json)

## 已归还计划的活动标志

原版 Disappear 在 0x3fd047 调用归还，然后在 0x3fd067 只清除活动字节，保留子对象引用。干净的归还路径会追加池成员并增加可用计数。原版 Appear 在下次获取成功后替换子对象引用。

对同一已观察到完成和归还的借出，Seek 在 Disappear 前计划清除活动标志。执行前再次核对原版执行、无偏移起始触发、队列以及配对回调清单。原字段和池状态保留给逆序恢复。三项定向验证覆盖原准备拒绝、当前证据变化拒绝、单次写入和原状态恢复。

在隔离副本的同谱 20 游戏秒请求中，渲染准备通过，事务进入提交。音频请求 19.958 秒，实际读回 19.957981 秒。进度、谱面坐标、音高、音源身份和偏移都符合本次阶段预期。此次失败发生在游戏态写入前，已读回完整原状态，进程正常退出。准备 290.94 秒，提交 82.98 秒，恢复及恢复读回合计 118.86 秒。该次实测确认进入提交，活动标志的实际写入与逆序恢复由受控用例覆盖。 [原版函数、阶段采样和实际回执](seek-returned-plan-recovery.json)

## 暂停跳转的采样帧与动态判定线（2026-12-12）

Steam 27110683 的 UnityPlayer 保留了 AudioSource.get_timeSamples 的注册入口。独立只读探针在《Pastel Lines》EASY 上读到 44,100 Hz、4,868,096 帧。19.958 秒经单精度乘法和截断得到第 880,147 帧，按原版秒数接口读回约 19.957981 秒。将该读数直接写回会落到前一帧。现在先确认原帧有可表示的逆向写入参数，再分别验证实际采样帧和秒数。

隔离实测运行 deea7191。20 游戏秒请求越过此前的音频冲突，调用栈先后进入画布缓存、位置、判定线投影和动态线写入。等待 1,500 秒后仍未收到同一请求的结果，正常关闭未完成，随后结束了该隔离测试进程。完整提交、回滚和恢复播放均未获确认。

后续优化单独验收。每次音符读取仍校验当前字段声明和接收对象。画布读数复用底层已经完成的前后检查。在同一 11 槽缓存提交用例中，配置核验由 3,045 次降到 1,725 次。按谱面距离裁掉的线段只记录跳过，按世界坐标裁掉的线段仍保留原版的坐标写入。缓冲区、线段状态和控制器按相同顺序读两轮，每轮保留完整来源检查，写入前仍核对当前值。

这些离线结果不能证明游戏帧率或跳转耗时已达标。下一步需要减少动态线每个采样点逐分量写入时的重复整图扫描，并验证写入前发生的外部修改仍会被拒绝。[采样、回执状态与各版本验证范围](seek-pcm-positions.json)
