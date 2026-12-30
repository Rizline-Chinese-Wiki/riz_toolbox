# RizToolbox 0.4.0 开发清单

当前只维护这份进度表。目标为 Windows x64、Steam 27110683、SDK 1.8.0。状态为开发预览。安装、实测和交付都按同一版本的文件验收。不同批次的实测按各自文件指纹记录。历史记录保留在 [validation](validation/)。

**[RC262 原版菜单与开发包](validation/steam-27110683-creator-stock-menu-20261230/)**　在原版设置添加按钮并弹出消息只需[两行代码](../templates/author-kit/README.md#在原版设置中加一个菜单)。四个管理页面独立维护，异步查询只提交一次。适配层每项能力只登记一次，补回精灵、字体和材质的操作说明。

**仍需改善切场**　本批隔离测试开了 8 局，6 次原版结算、2 次暂停重试，471 条官方成绩的摘要均未变化。两次暂停重试到后台确认新局运行分别为 9.08 和 7.95 秒。原版菜单操作、音符出现和返回选曲的画面仍需人工复核。[上批切场对照](validation/steam-27110683-local-retirement-20261230/)

## 本版能做什么

| 任务 | 已核对 | 发布前还要验证 |
| --- | --- | --- |
| [安装和升级](Player.md#更新与恢复) | 在隔离副本升级，保留模组开关和本地谱。另测全新安装、卸载和保留外部模组 | 普通玩家环境安装和还原 |
| [管理模组](Player.md#在游戏里管理模组) | 在 Player 导入和更新 ZIP。RC259 已实测「已安装」列出 9 个模组，能翻页、查看详情和返回 | 等待项与异常项的现场操作、手柄导航 |
| [游玩自制谱](Player.md#本地谱怎么开局) | RC259 已实测 F7、暂停菜单和原版结算页都能重开同谱。RC262 已在隔离副本复测重试、结算和返回 | 新包键鼠与手柄、非零成绩、音画和切场流畅度 |
| 查分 | 通过选曲页读取当前曲卡，前后核对官方成绩摘要 | 用已有非零成绩逐难度比对 |
| [制作模组](../templates/author-kit/README.md) | 用 Creator 生成 Fast/Late 模组，预览、打包、导入并更新。另用本批 ZIP 单独创建项目并打包原版设置菜单示例 | 新作者按教程独立完成，在游戏里核对显示 |

预览期间优先处理这些流程的阻断问题。任意时间跳转、更多原生扩展和在线模组商店留待后续版本。

重试中断的局不生成成绩。若只看到背景气泡，请按[排查步骤](Player.md#排查-f6-和-f7)保留同一编号的 `F7 诊断` 记录。

<details>
<summary>六批基础功能与历史实测</summary>

**[RC260 本地谱切场实测](validation/steam-27110683-local-transitions-20261230/)**　两次暂停重试后，后台在 8.00 秒和 7.90 秒确认同一张谱重新运行。上版同项为 9.64 秒和 9.65 秒。新包优先播放原版结算淡出，返回选曲时更早尝试恢复本地曲卡。缺少等级的谱面在曲师旁标注「未标等级」。

**[RC259 预览验收](validation/steam-27110683-player-managed-updates-20261230/)**　Player 可以直接更新已导入的模组，保留原有开关和配置。游戏的「异常与等待」页可跳到对应模组或需要启用的依赖。

**[RC258 隔离实测](validation/steam-27110683-local-deferred-music-20261229/)** 已完成 4 次启动、9 局本地谱，7 次进入原版结算页。长谱失败结算后等待了 12.53 秒，确认原曲停播后接入结算音乐。暂停重试到观察到同谱新局，SDK 排队用时 10.20 秒，直接调用用时 10.15 秒。开局初段仍有一次至少 50 毫秒的阻塞。

| 批次 | 本轮实现与验证 | 仍需完成 |
| --- | --- | --- |
| 1 运行成本、版本和生命周期 | 宿主只常驻场景观察。其余模块由启用的插件声明唤醒。曲库按场景、设置、原对象身份和结果变化失效。9 个旧跳转实现移至历史测试。添加能力快照及差异命令。原版 Retry、Back、Skip、GetJudge、Pause、Resume 按当前已核对的入口接入。已核验空框架与 Basic 的游玩开销，连续换曲 20 轮通过。BepInEx be.789 元数据扫描已补上隔离游戏的 CoreCLR 引用目录，并在当前源码隔离局中完成三插件、场景、开局和结束回调验证 | 真人通关的完整生命周期和正式发行验收 |
| 2 曲库、成绩、判定 | 曲师、谱师、谱面上限、收藏、高难度解锁、实时连击与原版显示值。SongBrowser 支持组合筛选、排序、选中当前曲包的 EASY 和单独请求原版 Play。[原版查分对照](validation/steam-27110683-official-score-card-20261229/)已区分未游玩和有记录的零分，核对本地谱开局前及返回后的成绩标签与 471 张官方谱面 | 正常通关结算和有实际打击的偏差样本 |
| 3 界面与设置 | Steam 27110683 标题页已核对四个原版音量属性和模组重载。仅取数据时不搜索滑块。选曲页复用原版设置按钮，临时调整和释放后四项原值已在实机核对。PlayKeys 等键盘可用再注册。[F6 和 F7 记录](validation/steam-27110683-play-keys-and-timing-20261229/)分别标明忽略、拒绝、受理与完成，换局后仍按原请求归属。[重试报告](validation/steam-27110683-retry-observation-20261229/)另列新局 ID、启动间隔和是否同谱。`-RetrySummary` 分开统计 F7 注册、按键、受理、派发和新局，支持读取已保存的连续分卷。两个模组各自持有一个作用域，颜色与音量覆盖在 20 轮交替停用和启用异常后均恢复。[双模组音量实测](validation/steam-27110683-shared-volume-20261229/)确认同值覆盖按优先级交接，释放后无持有者，重载前后四项均可读写。停用时只处理剩余模组，保留玩家手动调节的原版音量 | 仍需验证玩家拖动滑块时多个不同音量覆盖的现场表现 |
| 4 扩展与协作 | 四个 SDK 模组同局启用，GetJudge 前后配对与逐音符订阅共存。命令支持等待激活和开发模式下的单 DLL 重载。两个独立包之间已验证 20 轮服务撤回和恢复。隔离游戏连续 40 轮交替换曲和模组启停通过。[按谱面比较选曲页资源](Performance.md#按谱面对比换曲后的资源)已用三组历史记录复算 64 轮 | 仍需观察更长游玩期间的内存和切场景开销 |
| 5 本地内容 | 支持单曲 ZIP、[后台索引](validation/steam-27110683-local-import-20261217/)、多难度和同名保留。本地谱已接入[原版曲包栏、选曲卡和确认窗口](validation/steam-27110683-local-stock-ui-20261219/)，[选曲页隔离实测](validation/steam-27110683-creator-reload-20261221/)通过。此前版本已实测[框架直接重开本地谱](validation/steam-27110683-local-direct-retry-20261218/)、[暂停返回](validation/steam-27110683-local-native-back-20261218/)、[延后清理开局协程](validation/steam-27110683-local-init-retirement-20261218/)及[减少重复读取](validation/steam-27110683-local-init-audits-20261219/)。[暂停重试](validation/steam-27110683-local-pause-retry-20261223/)由关卡控制器执行。[原版结算页实测](validation/steam-27110683-local-result-page-20261228/)确认两次显示本局数据、原版按钮重试和返回，471 条官方成绩摘要未变。练习模组另跑两局，核对 HUD、暂停、结算文字和退场清理。[结算音乐实测](validation/steam-27110683-local-result-music-20261229/)核对了四次结算的音量、循环播放进度、停播及原版退场动画。练习模式自动暂停时，HUD 会等待原版界面与暂停事件同步后重新挂载。重试沿用同一份谱面校验结果，每次独立持有请求，重新检查音频与封面数据。[本地谱连续游玩](validation/steam-27110683-retry-observation-20261229/)中，已完成的协程调用释放记录槽位，仍保留原始启动归属和未确认的操作。 | 待复核实体 F6/F7、手柄、原版菜单点击、首段暂停、退出闪回与音画同步。结算重试由原版按钮触发，谱面资源仍由本地曲库加载 |
| 6 作者交付 | [LOCAL 一次安装](validation/steam-27110683-local-library-install-20261218/)可选曲库、浏览器和示例曲，6 局实测、重复安装和 29 个安装场景通过。卸载后核对 1,076 个原版文件。`New-RizSong.ps1` 支持单曲检查、导入、转码和同名保留。根目录含 `song.json` 的下载副本按去掉 ` (数字)` 后的 ID 预检，Player 在导入后说明如何找到曲目或启用缺少的模组。当前作者包包含 64 项能力、84 个接口、2 种项目模板、13 个独立示例和 63 条查询表达式。[Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/workflows/build.yml)提供常规包与验证结果 | LOCAL 包需要本地游戏文件和引擎验证记录，仍单独构建。上一版已确认真人开局、打击和结算。本版仍待手动复核和长时间试玩 |

</details>

## 平台重构

玩家安装一套运行时，团队模组与第三方模组使用相同的 SDK。Creator 在同一运行时上增加模板、编译与诊断。正式发行保留 Player 和 Creator 两个入口。当前仍是开发预览，以下状态按实际交付更新。

| 阶段 | 进度 | 剩余验收 |
| --- | --- | --- |
| 1 统一启动与安装 | [BepInEx 6 IL2CPP be.789](validation/steam-27110683-platform-20261219/)已接到 Developer 模式。[三个只读示例](../templates/author-kit/README.md#bepinex-只读示例)复用单一宿主的配置、依赖、场景、开局与结算通知。当前源码已在 [27110683 隔离局](validation/steam-27110683-bepinex-observers-20261221/)验证三插件均加载，解决 Mono.Cecil 缺少游戏 dotnet 引用的问题。[Player](Player.md) 统一安装运行时，支持 be.789 启动文件备份和卸载还原。Creator 可[离线调试作者的 BasePlugin](../templates/author-kit/README.md#离线调试-bepinex-插件)，与三个随包观察插件和一个独立 SDK 模组共享两局模拟事件。迁移前可逐项检查插件，`riz doctor --bepinex` 共用这份报告。[同批次安装与同局实测](validation/steam-27110683-player-creator-alignment-20261221/)已核对安装器备份、修复、观察收据和 206 项运行时文件。单曲 ZIP 由安装器导入，经过两次重试，三次开局仅生成两份有效结算，原版成绩未变。[玩家版安装与升级](validation/steam-27110683-player-cycle-20261221/)在原版副本完成常规版安装、曲目导入、升级、本地游玩版卸载和重装，卸载后核对 1,076 个原文件 | Unity 类型绑定、第三方插件准入、正式发行环境安装 |
| 2 开发体验 | 13 个独立示例统一使用 RizMod、ModContext 和单一清单。Creator 已提供 [Fast/Late 教程和七个 riz 命令](../templates/author-kit/README.md)，共用[能力目录](SDK.md#查找原版能力)，提供 50 个强类型入口和 13 个细分查询。安装器预检必需、可选和开发专用能力，F10 可对照运行状态。[单次控制](../templates/author-kit/README.md#排队调用原版暂停)绑定当前局次并提供异步回执。`riz doctor --game` 可读取最近一次启动的分段计时。`Get-RizRunReport.ps1 -Local` 已用[四次原版结算页](validation/steam-27110683-play-keys-and-timing-20261229/)核对局次和成绩。官方谱报告保留谱面编号来源，缺少关联记录时停止。等待回执的命令会在写入前检查同一目录对应的本机进程，确认已退出时立即提示。be.789 观察插件可按清单依赖使用强类型引用。`riz dev --offline` 支持[自动编译](../templates/author-kit/README.md#保存代码时自动编译)，加 `--preview` 可在独立进程查看[游玩与暂停文字](../templates/author-kit/README.md#在游玩和暂停时显示连击)和[两种结算](../templates/author-kit/README.md#预览两次结算)的内容、行数与错误。加 `--with` 可[同时预览两个 SDK 模组](validation/steam-27110683-creator-pair-20261222/)，按依赖顺序分配位置并标出各自占用的行数。用 [`--setting`](validation/steam-27110683-creator-settings-20261222/) 可在临时配置中试用开关和列表。[`--replay`](validation/steam-27110683-creator-session-replay-20261222/) 可用已保存的两局实机记录核对重试前后的事件和结算文字。[`--follow`](validation/steam-27110683-creator-follow-20261223/) 在独立进程订阅当前 Player 的场景、开局和结算，不用把模组装进游戏。普通模组和 be.789 项目按 SDK 包指纹[共用还原缓存](../templates/author-kit/README.md#构建缓存放在哪里)。用 `riz new --template hud` 或 `timing` 创建的项目已通过[打包、导入和升级检查](validation/steam-27110683-creator-hud-20261222/)。[`riz doctor --package`](../templates/author-kit/README.md#交付前检查包) 复用 Player 离线检查模组、单曲和主题 ZIP，支持模组目录和 JSON 报告，不执行模组代码。[实机热重载](validation/steam-27110683-creator-reload-20261221/)通过，`riz dev --once` 在同一选曲页更新代码并保留原设置页，重复执行时跳过相同 DLL。[连续保存实测](validation/steam-27110683-creator-save-20261221/)已在原版设置页和本地曲卡通过。Creator 在签发构建回执或 ZIP 前核对编译后的入口类型全名与大小写。`riz dev --offline --preview --setting` 支持一次预览最多 16 项开关和列表值，遇到冲突不启动回放。编译失败保留旧版，重叠保存只重载最终版，重存相同内容不重载。独立 SDK 模组已在[真实选曲页连通九个开发面板页面](validation/steam-27110683-panel-pages-20261221/)，面板重新启用后再完成一轮 | 实体 F10 按键和实机画面 |
| 3 原版 UI | 已接入本地曲包栏、曲卡和[原版结算页](validation/steam-27110683-local-result-page-20261228/)。公开接口已在游戏内两次定位安装器导入的曲目。停用后选曲及浏览器资源释放，重新启用可重建列表与收藏标签。SDK 可在主菜单和选曲页的原版设置中注册按钮。`ctx.Menu.ReadButtons()` 可查本模组按钮的挂载状态。[隔离实测](validation/steam-27110683-menu-attachments-20261222/)确认模组管理、查分和上局判定在首次选曲及结算返回后均挂载成功。已验证 20 轮离线重建、启停和过期确认，选曲操作仅在选曲页可用。已安装页可在停用前[查看运行中的直接与间接依赖](validation/steam-27110683-startup-and-mod-impact-20261229/)，多个依赖路径只列一次。「关于与诊断」可查看[异常与等待列表](validation/steam-27110683-retry-observation-20261229/)，按异常、等待分组，列出首个未就绪的必需依赖和建议。官方曲目和本地谱的结算页共享同一批文字注册。[LiveInfo](../templates/author-kit/README.md#在游玩和暂停时显示连击) 已改用原版游玩 HUD 和暂停菜单，两处共用本局数据。`ctx.UI.ReadTextSections()` 和开发面板可查各段文字的显示位置、占用行数和失败原因。[两局实测](validation/steam-27110683-text-attachments-20261222/)核对了游玩、暂停、继续、本地结算和回到选曲页后的清理。[设置与列表菜单](Ui-input-navigation.md)支持持久化开关和 2 至 4 项单选，均使用原版按钮和确认框。[设置与选曲修正](validation/steam-27110683-settings-song-cards-20261223/)按设置画布判定入口、修正封面创建与等级显示，并为原版排序区留出空间。[RC247 首包实测](validation/steam-27110683-local-pause-retry-20261223/)已确认两个「模组 → 已安装」入口、三页翻页与返回、双封面、Easy 及顶部布局 | 手柄、异常列表实机布局和查分非零样本待测 |
| 4 官方模组 | Player 已集成[模组管理](../templates/author-kit/samples/ModManager/Plugin.cs)、本地曲库、原版曲包栏入口、游玩快捷键、后台播放、判定分析、主题和[查分](../templates/author-kit/samples/SongScores/Plugin.cs)，可独立选择。启停由玩家确认，复用宿主依赖处理和激活记录。查分仅在点击时读取一次当前曲卡，可选全部难度、当前难度或未通关与无记录。本地曲目可按难度[查看最佳、最近成绩和定位曲卡](Player.md#查看本地成绩和定位谱面)。原版弹窗停留、内容更新和记录恢复已通过离线联测。判定分析区分原版 Fast/Late、采样计数与可换算的偏差。Steam 27110683 只提供原始单位，缺少有效毫秒样本时不会显示零值分布。可从[设置 → 上局判定](Player.md#查看上局判定)回看原版计数，日志和结算行可独立关闭。[升级与两局实测](validation/steam-27110683-judgement-summary-20261221/)验证报告独立，弹窗操作已用独立作者包离线验证。[练习工具](../templates/author-kit/samples/Practice/Plugin.cs)在受保护的本地局次中复用原版暂停并显示原因。它与 PlayKeys 共用单次请求，已各通过 20 轮模拟验证。[两局漏击实测](validation/steam-27110683-practice-pause-20261222/)核对了暂停发起者、原版文本控件、另一模组的 HUD 恢复及独立结算。[常规和本地游玩版各 20 轮启停](validation/steam-27110683-player-cycle-20261221/)已在玩家模式标题页通过。[九个随包模组与独立 SDK 模组](validation/steam-27110683-background-play-coexistence-20261221/)已在标准本地游玩包共存。后台播放支持多个模组共享监听，两局均收到各自的判定报告，重试和返回后 471 条原版成绩未变 | 真人打击的 Fast/Late、偏差单位标定、实际切窗及手柄交互 |
| 5 进阶作者 | [Creator 开发面板](../templates/author-kit/README.md#打开开发面板)支持 F10 和设置入口，九页查看会话、模组、能力、适配、UI、原版回调、耗时、[模组依赖与冲突](../templates/author-kit/README.md#查看模组依赖与冲突)及修改审计，可按需[浏览原版控件层级](../templates/author-kit/README.md#查看原版控件)，支持在主菜单或选曲页从[原版弹窗确认启停和重载](../templates/author-kit/README.md#在-f10-面板重载自己的模组)，卸载面板时恢复运行配置。[进阶作者](../templates/author-kit/README.md#同时验证一个-sdk-模组)可创建、检查、编译和打包 be.789 项目，配置按项目保存。收到 [be.789 ZIP](validation/steam-27110683-creator-observer-zip-20261222/) 可直接检查或离线试跑，无需源码。源码和 ZIP 可与 SDK 模组[共同观察当前游戏](../templates/author-kit/README.md#边玩边查看回调)，也能回放已保存的事件。ZIP 使用临时设置，声明原生库的包每次都要授权。[C++ 模板](../templates/author-kit/README.md#调用自己的-c-库)支持检查、编译、打包和显式授权的离线调用，复用同一批结算事件。[原版回调](Exact-hooks.md)按订阅分别接入判定、暂停、继续、重试、暂停菜单返回和跳过，支持逐项报错及释放。面板 UI 页可查各模组的原版按钮状态和失败原因。F10 的「效果 → 查看音量」[分别显示四项原版读数、基线、最近生效值和持有者](../templates/author-kit/README.md#查看原版音量和覆盖来源)。恢复失败时暂不显示归属，设置模块会在下一次更新处理仍由框架持有的值。[两轮隔离实测](validation/steam-27110683-creator-volume-view-20261229/)核对九个主页面、音量页、F10 注册、按钮重挂、共享读取服务和关闭面板后的配置还原 | 绑定生成（be.789 无法直接识别本版元数据）、原生依赖的实机准入与独立游玩策略 |
| 6 内容与发行 | Creator 可[按难度建立曲目](../templates/author-kit/README.md#用自己的音乐制作三难度曲包)，转换音频、导出试听目录和单曲 ZIP。Player EXE 可导入 Creator 模组、单曲和无代码主题 ZIP。带同版引擎验证的 [LOCAL 构建](Install-V5.md#打包本地游玩版-player)使用相同安装器。主题可从游戏内切换，停用交还颜色、图片和字体。[本地收件箱与待办](Player.md#在游戏里安排导入更新或卸载)通过 SDK 申请导入、更新和移除，由安装器独立复核。Actions 校验运行时、Creator 和 13 份示例 ZIP 的对应关系，`riz doctor --game` 可定位变动文件 | [玩家模式实测](validation/steam-27110683-player-content-20261221/)已核对选曲、按钮颜色恢复和三次退出后的待办处理。仍待手动操作和发布验收。在线目录托管方式未定 |

## 怎样判断某项能力能否使用

没有游戏时，在解压后的作者包中执行 `.\riz.cmd doctor --capability riz.gameplay.controls`，打开 `sdk/API.md`，或运行下面的命令。可用 `-Json` 导出，结果只反映 SDK 的声明，不能写入游戏历史。`Declared` 代表已声明服务，`Reserved` 代表预留 ID，`Missing` 代表 SDK 不认识该 ID。

```powershell
$ref = ./Get-RizCapabilities.ps1 -SdkDirectory ./sdk -PluginManifest ./samples/LiveInfo/plugin.json
$ref.plugin.required | Format-Table id, state, usage
$ref.capabilities | Where-Object area -eq '设置' | Format-List id, example, limit, members
```

开发者模式下，在需要核对的游戏场景运行以下命令。保存历史时会按 GameAssembly 指纹区分游戏版本，并自动选择最近的另一版对比。同版本切换模组组合、场景或进度也会改变运行状态，请尽量在相同条件下比较。

```powershell
$r = ./scripts/Get-RizCapabilities.ps1 -GameDirectory $game -HistoryDirectory ./history
$r.snapshot.capabilities | Format-Table id, state, verification, reason
$r.changes | Format-Table
($r.snapshot.capabilities | Where-Object id -eq 'riz.catalog.read').operations
```

也可传 `-StatusPath <status.json>`，用 `-CompareTo` 指定旧状态文件或先前的 `-Json` 输出。报告只读取已写出的文件，不唤醒模块。`Dormant` 表示尚无需求，`Waiting` 表示条件未满足，`Unsupported` 表示该适配明确不可用。操作级别仍要检查 SDK 返回值。未声明场景的空数组不代表全场景支持。采样事件不能用来认定某个原版方法执行过。

检查具体模组时加 `-PluginManifest ./templates/author-kit/samples/LiveInfo/plugin.json`。`$r.plugin.sdkInRange` 显示 SDK 是否在清单指定的范围内，`$r.plugin.required` 按清单顺序列出能力和操作。`Missing` 表示快照中查不到该能力。此检查不加载插件，不会更改能力历史。依赖、冲突和当前场景中的实际调用结果以宿主为准。

## 开发时查看现场

在有效的 Developer 会话运行 `./scripts/Get-RizCapabilities.ps1 -GameDirectory $game -Overview`。面板复用最近一次宿主快照，显示场景、控制器和信息对象是否已观测到、生命周期、插件错误与资源数、能力状态和 P99 最高的八项回调。阶段是观察器最近报告的状态，当前局次标识与暂停状态只在同一场景的对象仍有效时显示。最近 16 项变化区分采样和原版回调。启用面板不会激活休眠模块。

- 在隔离副本的《Pastel Lines》EASY 读取同一局的曲目、对象状态与暂停，再经原版返回选曲。局次和对象已移除，终止事件来源为 `VerifiedCallback`。宿主 37 项、游戏 96 项与脚本回归通过。前一批本地内容的 [Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/49192562554) 已通过。

## 构建与验收

在隔离副本运行 `scripts/diagnostics/Test-FrameworkSoak.ps1 -IsolatedGameDirectory $game -Out $freshDirectory`。每次使用新的输出目录。需要 Developer 模式，关闭验证插件。游玩与换曲还需要安装两个开发探针 `probe.stock-official-play` 和 `probe.r14.official-control`。脚本只关闭自己启动的进程，结束时核对启用记录。

| 命令参数 | 核对内容 |
| --- | --- |
| `-Scenario Gameplay -SteadySeconds 20` | 原版重试进入新局，停用探针。空框架和 Basic 各采样至少 20 秒。重新观察时应更换控制标识，同一局不重复发开局和结束 |
| `-Scenario SceneCycles -Cycles 20` | 交替开局《Pastel Lines》和《Gleam》EASY，每轮暂停并返回选曲，停用再启用三个 Basic 模组。检查场景和局次、事件顺序、资源和服务视图 |
| `-Scenario Title -Cycles 0 -SteadySeconds 20` | 在标题页分别记录两组稳态窗口 |
| `-Scenario LevelList -Cycles 0 -SteadySeconds 18` | 经原版 Play、暂停与返回进入选曲页。停用两个探针，在同一次选曲页中依次测量空框架和 Basic |

### 给玩家和谱师的曲包示例

[曲包工具实测](validation/steam-27110683-local-song-pack-20261217/)使用同一份 120.25 秒双声道 WAV 部署 Easy 和 Hard，另用短曲核对重试与返回。两首 90 秒音频在独立测试中的登记留存从约 60.6 MiB 降到约 1 KiB，仅统计音频的托管堆增量。[之前的切场景测试](validation/steam-27110683-local-transitions-20261217/)和首包记录保留作对照。

2026-12-17，用[首个可独立结算的交付包](validation/steam-27110683-local-20261217/)复测。安装示例后，独立的测试模组从 `sample.local-library` 选择《Tide Signal》Easy 并请求原版开局。请求至回执约 17.02 秒，回执至独立结算窗口约 12.54 秒，包含游玩时间。实际窗口与 SDK 同为 1 个 Miss。原版结算入口增量为 0，471 条最佳成绩摘要不变。

玩家请按 [Player 安装说明](Player.md#本地谱怎么开局) 操作。标有「本地游玩」的单文件安装器带有已验证的 LOCAL 启动组件，在启用曲库和本地入口后可以请求独立游玩，无需设置 Steam 启动参数。GitHub 常规构建只开放浏览。隔离副本已通过命令行核对开局、原版结算控件和返回。手动操作及手柄仍待核对。

以下是**脚本安装的单独 V5 候选包**操作，不能与 Player 叠加。`$game` 指向当前游戏目录。

如果 LOCAL 包包含 `local-library.json`，可参照[一次安装自制谱曲库](Install-V5.md#一次安装自制谱曲库)，用 `-WithLocalLibrary` 同时安装曲库、浏览器和示例曲。退出游戏，在 LOCAL 包解压目录执行以下命令。之后在 Steam 启动选项中加入 `--riztoolbox-local-play`。

```powershell
./scripts/Install-EngineTransportCandidate.ps1 -GameDirectory $game -WithLocalLibrary
```

只需要单独部署模组时，也可把 `RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip` 解压到已安装框架的游戏目录。两种方式任选其一。已有启用设置会保留。如果曲库未启用，进入选曲页后在 LOCAL 包的解压目录执行以下命令。

```powershell
./scripts/Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'sample.local-library,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
```

两个模组的 `Succeeded` 都为 `True` 后，进入 **开始 → 选曲页顶部「本地谱」**。选择《Tide Signal》Easy，点 **PLAY**。顶部「收藏」可筛选，顶部「返回」可切回原版曲库。游玩中使用原版暂停菜单。本局结束后，在游戏原有的结算页查看「本地谱」成绩。点「重试」再玩一次，点「返回」回到选曲页。重试要重新加载关卡，请勿连点。暂停中重试的上一局没有结算成绩。

自制谱放到 `BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/`，一曲一个文件夹。示例文件和多难度填写方法见[作者包说明](../templates/author-kit/README.md#直接放入自制谱)。

只做曲包时无需编译模组。在作者包根目录运行以下命令。第一条生成可编辑的文件夹，替换其中的文件后再检查和打包。已有合规的 PCM16 `song.wav` 时会原样复制，只有显式指定 `-Audio` 才调用 FFmpeg。

```powershell
./New-RizSong.ps1 ./samples/LocalLibrary/Charts/tide-signal -Folder ./my-song
./New-RizSong.ps1 ./my-song
./New-RizSong.ps1 ./my-song -ArchivePath ./my-song.zip
```

收到单曲 ZIP 时，在作者包里运行 `./New-RizSong.ps1 ./my-song.zip` 检查。关掉游戏后加 `-GameDirectory $game` 导入。同名默认停止，想保留两份再加 `-KeepBoth`。重名曲目在列表、开局提示和独立结算中都有标记。详见[单曲 ZIP 导入与验证](validation/steam-27110683-local-archive-20261218/)。

文件夹曲库登记时会读完整音频计算摘要，每首只保留索引，不常驻整首采样。开局时核对所选文件，分块填入 Unity 的完整 AudioClip。重试复用原文件读取句柄，最后一个使用者退出后关闭。更换同名文件后请刷新曲库。单个 WAV 最多 32 MiB，上传时整首音频和曲绘合计最多 64 MiB。音频预算、可选转码和直接部署见[制作曲包](../templates/author-kit/README.md#检查和打包自己的曲目)。

LocalLibrary 只引用公开 SDK。每次进入主菜单或选曲页时，[后台导入](Audio-content.md#后台导入文件夹)比较文件名、字节数和修改时间，保留未变曲目的注册。新增或有变化的歌曲逐首读取和校验，原版谱面解析与发布仍在主线程执行。切换场景、开局或停用模组会取消尚未完成的导入。每首歌独立持有资源和曲目登记。新资源先做校验，损坏的文件不能冒充旧曲，登记失败时尝试恢复旧版本。作用域随替换、删除或停用释放。导入动作不会自动请求游玩。

### Steam 27110683 的 LOCAL 试玩包

普通 Runtime 和 Basic 继续提供本地曲库浏览。引擎候选包单独构建，只认 27110683 的游戏文件、适配表和本次生成的原版方法表。安装时会再次核对。单独添加启动参数不能让普通包支持开局。旧版 25977441 的验证结果不用于新版。

在 Windows x64 的 PowerShell 7 中，准备对应的游戏副本、引擎内核构建目录和同版引擎的两份启动验证记录，运行下列命令。脚本只构建和检查，不会安装或启动游戏。

```powershell
./scripts/Build-SteamLocalPreview.ps1 -GameDirectory $game -OutputDirectory $freshDirectory `
  -KernelDirectory $kernel -InteriorClosurePath "$evidence/interior-closure.json" `
  -ColdTracePath "$evidence/cold-trace.json" -Workers 4
```

若要把曲库随包交付，在构建或重新组包时加上 `-LocalLibraryDirectory "$kitTest/local-library-demo"`。`$kitTest` 是同版 `Test-AuthorKit.ps1` 的输出目录。安装器会检查八个文件和对应的候选包清单。省略该参数时，产物保持为纯框架。

映像测试默认逐项运行，最多四个低优先级进程。中断后可以指定新的输出目录，用 `-EvidenceManifest "$firstOutput/evidence-paths.json" -ResumePartialProof "$firstOutput/partial/fixture-result.json"` 代替上述内核和启动记录参数。续跑保留同一路径和同一批输入，复查每个进程的退出记录、日志和结果。任何输入变更都要重建。全部完成后可单用 `-EvidenceManifest` 重新组包。

升级和回滚测试用已交付的普通 Runtime 解压目录作为起点。打包过程中的 `base` 目录已经包含同一份新加载器，不能验证升级中断后的恢复。`$v3` 仅作为旧版不匹配的反例读取，不加载或安装。

```powershell
./scripts/Test-EngineTransportCandidateInstall.ps1 -CandidateDirectory "$freshDirectory/candidate" `
  -GameDirectory $game -BasePackageDirectory "$runtime/artifacts/package" `
  -BaseManifestPath "$runtime/artifacts/package-manifest.json" -RejectedV3HelperPath $v3 `
  -OutputDirectory $matrixOutput
```

本地谱实测只用独立的游戏副本和纯 SDK 曲包。开启 Developer 模式，关闭验证插件。在新的结果目录下运行 `./scripts/diagnostics/Test-LocalCatalog.ps1 -IsolatedGameDirectory $game -KitDirectory $authorKit -Out $testOutput -RunSong -IsolatedDesktop`。该选项为测试进程分配独立的 Windows 桌面，无需切换用户桌面或发送激活消息。无法创建时会报错并停止。若已装入同批文件夹示例，可再加 `-UseInstalledFolderDemo`，仅允许选择该模组登记的示例曲。脚本读取同一宿主会话的事件，在游戏退出、模组移出和原启用记录恢复后才生成 `catalog.json`。本地谱需要核对原版 `LevelOver` 控件读回、SDK 结果、成绩保护状态和开局前后的官方最佳成绩摘要。

首次适配、加载和首局结算的记录见[初次验证](validation/steam-27110683-local-20261217/)。后续[重试和返回验证](validation/steam-27110683-local-actions-20261217/)按每次实测的压缩包分别记录。切换到另一份压缩包后需要重新核对文件指纹。

用 `-ResultAction Return` 或 `-ResultAction RetryAndReturn` 时自动检查原版结算页。验收脚本核对 `LevelOverControl.Start`、`Retry` 和 `Back` 的拦截次数。原版 `SetDetails` 负责显示本局数据，保存官方成绩和加载官方曲目的逻辑保持关闭。命令行报告的 `requestToAccepted` 是提交请求到得到回执的时间，`acceptedToWindow` 包含场景加载、游玩和生成结算界面的时间。两者都不等于单帧耗时。`returnToListScene` 记录到原版选曲场景变更的时间，缺少唯一匹配事件时省略。`returnToVerifiedList` 还包含至少 4 秒的选曲页稳定性观察。

### 用 SDK 测试自制谱的返回和重试

在 `Test-LocalCatalog.ps1` 的 `-RunSong` 命令后追加下列参数。每次使用新的输出目录。

| 参数 | 测试内容 |
| --- | --- |
| `-IsolatedDesktop -ResultAction PauseBack` | 同一局调用原版暂停和返回。核对原版接受了返回请求，SDK 收到本局的中断记录，期间未打开结算窗，也未调用 `RequestReturn()`。 |
| `-ResultAction Return` | 等待原版结算页，用 `RequestReturn()` 触发原版返回按钮。核对回调、选曲场景、待清理局数和后台任务。 |
| `-ResultAction RetryAndReturn` | 从首次结算调用 `RequestRetry()`。新句柄须得到新一局的结果，再请求返回。两局要使用同一份谱面，分别核对原版结算页、按钮回调、资源释放和 SDK 读数。 |
| `-ResultAction RetryAndReturn -TestPauseRetry` | 先从结算重试。第二局经原版暂停、继续，观察至少 3.6 秒后再次暂停并重试。检查第二局没有结算，第三局结算后返回选曲。用 `-IsolatedDesktop -StandardPlayerZip <player.zip>` 可核对标准版全部九个模组。暂停重试必须出现 `Level → ToLevel → Level` 和该局原版卸载回执，结算页重试必须收到一次原版按钮回调，再通过本地谱加载流程开局。 |
| 另加 `-StandardPlayerZip <player.zip> -TestQueuedRetry` | 与 `-TestPauseRetry` 联用。四步都走 PlayKeys 使用的 `IGameplayControlService.Request`，逐条匹配命令 ID、受保护的本地局次和派发回执。新局仍由原版生命周期及实际曲目确认。隔离测试不发送键盘事件，实体 F6、F7 与焦点仍需人工复核。 |
| `-IsolatedDesktop -UseInstalledFolderDemo -TestLatePlayback -ResultAction Return` | 自制谱结算并返回选曲后才启用只读播放控制模组。检查同一会话从准备到 Ready 的记录，保留 `late-ready.json` 和 `late-playback.log`。需要同版文件夹示例。不会执行变速。 |
| `-LongChart -ResultAction Return` | 默认在临时工程中把示例音频扩展到约 120 秒，14 个 Tap 从第 105 秒开始。无需模拟输入，适合测量谱面播放时的基础开销。 |
| `-LongChart -DenseTail -ResultAction Return` | 保持相同音频和首个 Tap 的时间，末段改为 112 个 Tap，每秒 8 个。对照原版失败、LOCAL 独立结算和返回选曲。原版可能提前结束，脚本分别保存编排数量与实际结算计数。 |
| `-TestDeferredResultMusic` | 隔离副本启用 Developer 后，配合 `-IsolatedDesktop -UsePlayerLocalOptIn -RunSong -LongChart -DenseTail -ResultAction Return -TestResultPage -TestResultMusic -TestResultExit`。探针会保留结算页 30 秒，核对原曲停播、结算前奏、循环进度与返回。玩家可随时操作。 |
| `-UseInstalledFolderDemo -LongChart -ResultAction Return` | 需要 FFmpeg。用作者包生成双声道 44.1 kHz、120.25 秒的示例曲包，安装时核对五个文件的摘要。默认选 Easy，加 `-DenseTail` 选 Hard。退出后把生成的曲包移回本轮结果目录，保留原示例。 |

`-LongChart` 或 `-ResultAction RetryAndReturn` 会自动开启耗时诊断。正常启动默认关闭。每 1024 个宿主更新汇总一次耗时达到 1 毫秒的模块和阶段。模块可能包含在阶段内，两组统计不能相加。

定位切换卡顿时先看 `catalog.json` 的 `observedLatencyMs`，再看 `transitionStages`。后者按本次启动中各条命令的起止事件分组，同名阶段多次出现会逐条保留。每条包含耗时、当前线程的托管分配字节数和完整映像检查次数。只记录达到 10 毫秒的阶段，缺项不能按零计算。返回验证包含至少 3 秒选曲页停留。

```powershell
$report = Get-Content "$testOutput/catalog.json" -Raw | ConvertFrom-Json
$report.observedLatencyMs
$report.gameplay.opening  # 长谱开局的实际采样秒数、帧数和新增长帧数
$report.transitionStages.retryToRunning | Sort-Object elapsedMs -Descending |
  Format-Table stage, elapsedMs, allocatedBytes, fullImageAudits
```

长谱报告把开局和稳态分开。`gameplay.opening` 从首次采到 Playing 算起，到相隔至少 8 秒的第一条样本为止。用两次累计计数之差报告这段时间的帧数和耗时至少 50 毫秒的帧数。实际秒数取决于采样间隔。首条样本之前的请求和加载耗时可查 `observedLatencyMs` 与 `transitionStages`。

稳态数据从开局区间结束时起算，至少 45 秒。分位数只统计完全落在稳态区间内的 2048 帧窗口。`gameplay.ndjson` 保存原始计数，`catalog.json` 中的 `gameplay.withinBudget` 只反映框架稳态开销。密集末段只检查编排、原版超时判定、失败和返回。原版可提前终止，最终计数不能当作逐音符回调次数。两组都没有实际打击，无法评估手感。

<details>
<summary>早期性能、设置和安装验证记录</summary>

### 空闲输入和画布刷新

2026-12-16，本批隔离副本使用下列 SHA-256 前 12 位对应的 Basic 包。Adapter 为 `de0be0d06302`，Core 为 `f85dad5f0e57`，Loader 为 `70e961e2e972`，Runtime 为 `3460cd264d02`。创建窗口时仍让 Unity 刷新布局。每帧读取当前画布投影，不再强制全局重排。空闲时跳过选中对象和鼠标落点查询。无窗口且无待处理输入时，场景检查推迟至创建窗口或收到输入时。来自旧场景的按键失效。

| 场景及配置 | 更新样本 | 每次托管分配 | 最差窗口 P95 / P99 | 峰值 |
| --- | ---: | ---: | ---: | ---: |
| 选曲页空框架 | 17,727 | 1,131 B | 0.0995 / 0.1358 ms | 1.6871 ms |
| 选曲页 Basic | 12,953 | 36,600 B | 0.5661 / 0.7505 ms | 26.7577 ms |
| 标题页空框架 | 56,564 | 962 B | 0.0707 / 0.0850 ms | 0.5807 ms |
| 标题页 Basic | 44,701 | 2,970 B | 0.0678 / 0.0986 ms | 2.2279 ms |

- 在 `Title` 和 `LevelList` 分别使用 `-Cycles 0 -SteadySeconds 18`。Basic 选曲页每次更新从上批的 45,315 B 降到 36,600 B。标题页的每帧事件从 1,772 B 降到 28 B。以上四组均未观察到 ≥50 ms 的框架回调。采样覆盖框架更新，不能据此推断游戏整帧时间。
- `-Scenario SceneCycles -Cycles 4` 交替使用两首官方 EASY，每局各观测到一次开局、暂停和原版返回，四局标识不同。每轮停用后释放所有项目，重新启用后三个模组的作用域、资源及服务视图数量稳定为 `2/9/3、2/7/4、2/5/2`。三个有效进程均正常退出且启用记录校验通过。另一次选曲页流程中断，缺少 Basic 完整窗口和退出记录，已还原配置、排除该次数据并重新实测。
- 界面与输入 120/120、核心 28/28、Basic 21/21。独立作者包七个示例通过。玩家 ZIP 的安装、升级、卸载保留用户文件及重新安装四步通过。

### 原版调用的分配量与选曲页开销

2026-12-16，在 Steam 27110683 隔离副本中对照 [上批版本](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/commit/6c298435d53e6556fea5c407be09f3dcd21e77ee) 与本批玩家包。Runtime DLL 的 SHA-256 前 12 位分别为 `bd7d27ffe640` 与 `3460cd264d02`。各组预热 8 秒，每段采样至少 18 秒。分配量按宿主更新线程的计数差除以更新次数。延时取实测窗口中最高的框架回调分位数，单位为毫秒。

| 场景 | 配置 | 平均分配 B/次，改前 → 改后 | P95，改前 → 改后 | P99，改前 → 改后 |
| --- | --- | --- | --- | --- |
| 选曲 | 空框架 | 1097 → 1101 | 0.0637 → 0.0706 | 0.0916 → 0.1004 |
| 选曲 | Basic | 159247 → 45315 | 0.8453 → 0.7834 | 1.1886 → 1.0632 |
| 标题 | 空框架 | 960 → 963 | 0.0609 → 0.0656 | 0.0862 → 0.0878 |
| 标题 | Basic | 6356 → 4736 | 0.0938 → 0.1394 | 0.1706 → 0.3530 |

- 选曲页 Basic 更新样本 10744 → 11437 次，每次分配减少 71.5%。其中每帧事件约 149344 → 39692 字节。标题页分配也减少，但这一轮尾部延时上升。各组稳态计数均无 ≥50 毫秒回调。两种场景只说明框架更新耗时，尚不能据此推算整帧或打歌体验。
- 各有效进程均正常退出，模组启用配置校验通过。改前另有一次隔离进程在宿主上线前退出，未进入采样，重新启动后采集。两次选曲均观察到原版自动暂停，随后调用原版返回。
- `dotnet run --project tests/RizToolbox.Runtime.Tests -c Release -- --measure-runtime-invoke` 用合成元数据、真实参数缓冲区和原有调用路径，每类预热 500 次再测 4096 次。无参静态、无参实例、单数值、单引用和双引用分别为 576 → 0、920 → 48、1184 → 160、1112 → 136、1912 → 384 B/次。保持方法签名、原生调用次数、线程和根句柄检查，覆盖嵌套调用及 0、1、8、9、128 参数边界。带原生夹具的运行时 405/405，界面和输入 117/117。

### 可选后台播放与游玩报告

2026-12-16，Steam 27110683 隔离副本。Basic 的 Loader、Adapter、Core 的 SHA-256 前 12 位分别为 `7edbf862ab4c`、`ee814bd95282`、`7ef196106d94`。Runtime 15 项、Basic 21 项逐文件核对。解压同批作者包，独立编译两种模板和七个示例。后台播放只随示例提供，普通玩家包默认保持原版行为。

- `./scripts/diagnostics/Test-ManagedReload.ps1 -IsolatedGameDirectory $game -KitDirectory $kit -Out $freshDirectory -TestSettingRestore -WithBackgroundPlay` 在同一选曲场景打开一次设置，设置模组重载后仍有四个可覆盖项。临时调整两次后四项恢复，持有者为零。验证插件在运行中重载被拒绝，停用后可以替换。
- 后台播放只在启用时查找宿主线程自己的唯一 Unity 顶层窗口。现在同一进程的多个模组共享一个窗口监听，最后一个作用域释放后才还原失焦通知。窗口销毁后会重新绑定。离线窗口检查 9/9 通过，并在隔离本地游玩包中与九个随包模组共存，覆盖两次局次、重试、暂停、继续和返回选曲页。
- 运行作者包中的 `./Get-RizRunReport.ps1 -GameDirectory $game` 核对同一局开局、结束、成绩与判定报告。需在游玩前启用 LiveInfo、HookMonitor 和 JudgementAnalysis。加 `-RequireClear` 只接受有实打偏差的通关。旧版真实失败日志按完整文件和四段轮转文件分别解析，均保留 100 Miss、100 对回调和零条有效偏差。仅验证解析器，不计作本批通关。详见[示例说明](../templates/author-kit/README.md)。

### 开发预览的换曲稳定性

2026-12-16，上一批 [Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/49747082805) 对应的主分支源码为 `14a7b76a`。使用下面“外部请求和重试倒计时”记录的本地 Basic 包，在一个进程执行 `-Scenario SceneCycles -Cycles 40`。两首 EASY 各 20 局，每局仅一次开始、一次观察到暂停、一次原版返回结束。没有主动发送暂停指令。40 次停用后，三个 Basic 模组共 120 份资源记录的作用域、持有资源和服务视图均清零。每轮重新启用后的两次稳定采样一致。进程正常退出，启用配置已还原。

| 每 10 轮在选曲页采样的中位数 | 1–10 | 11–20 | 21–30 | 31–40 |
| --- | ---: | ---: | ---: | ---: |
| 工作集 MiB | 689.22 | 695.59 | 697.24 | 698.08 |
| 进程私有内存 MiB | 915.63 | 925.75 | 927.41 | 927.99 |
| 句柄 | 2476 | 2480 | 2468 | 2472.5 |

后 20 轮工作集和私有内存的两组中位数相差均小于 1 MiB。以上观察包含游戏、宿主和两个探针，不能据此排除缓慢增长。同批标题页分别测量 18 秒，空框架 59,074 次，最差窗口 P95 / P99 为 0.0618 / 0.0794 ms。Basic 41,389 次，对应 0.0914 / 0.1457 ms。两段稳态内均未记录到 50 ms 以上的框架回调。切场景和启停期间出现过慢调用，未计入稳态。

### 外部请求和重试倒计时

2026-12-16，在 Steam 27110683 隔离副本中核对。Basic 的 Loader、Adapter、Core 的 SHA-256 前 12 位分别为 `89554823ec15`、`ee814bd95282`、`7ef196106d94`。此批和设置页批次分别验收。

- Windows 下，旧版读取配置时会占用文件直到 JSON 解析结束，导致命令行偶发无法提交原版 Play 请求。现在先读取有大小上限的快照并关闭文件，再解析。命令行只重试尚未发布的同一份临时文件，最长一秒。并发替换测试在修复前失败，修复后当前读取获得旧值，下一次获得新值。
- 原版 Retry 的倒计时阶段也会报告 Playing。开发脚本现在要求同局、同控制器、跨帧的正向游戏时间。暂停时记录最近一次可用的 Unity 焦点采样，不自动继续。缺少采样时保持未知。
- 《Pastel Lines》EASY 实测中，应用焦点为假而界面焦点为真。原版重试进入新局后又暂停。四模组测试和开销测试均按预期中止，未计入通关或性能验收。两个进程正常退出，启用配置逐字节还原。
- 核心 28、UI 和输入 117、存储 21、Python 诊断 42 项通过。另通过重试时钟、示例成绩和选曲页资源三组脚本。前一批设置页玩家包已通过安装、升级、保留用户文件卸载和重装。

### 选曲页打开原版设置并恢复音量

2026-12-16，Steam 27110683 隔离副本，Basic 包的 Loader、Adapter 和 SDK 的 SHA-256 前 12 位分别为 `ddce4ad55d63`、`5e395832e80d`、`146fcb15ec58`。运行 `./scripts/diagnostics/Test-ManagedReload.ps1 -IsolatedGameDirectory $game -KitDirectory $kit -Out $freshDirectory -TestSettingRestore`。详见[设置接口](Game-settings.md)。

- 在同一代选曲场景中，独立模组通过 `game.level-list.open-settings` 调用一次原版按钮。可覆盖项从 0 增至 4，重载后仍为 4，未再次点击。
- 另一个仅引用 SDK 的模组对一项非主音量先后执行两次临时调整。每次都读取原版值、范围和持有者。释放后四项读数逐位等于初始值，持有者为零。游戏正常退出，启用配置已还原。
- 该测试不操作系统音量，不检验滑块图像、手动拖动或实机多模组竞争。

### 设置读取与模组重载

2026-12-15，在隔离副本中安装包含设置优化的 Basic 包。Loader 的 SHA-256 前 12 位为 `5e407765d9b1`，Adapter 为 `d1810160f9ef`，SDK 为 `146fcb15ec58`。Runtime 15 项和 Basic 21 项逐文件核对。安装、升级、卸载和重装四项通过。解压作者包后，两种模板和六个示例均独立编译成功。

- 在仓库执行 `./scripts/diagnostics/Test-ManagedReload.ps1 -IsolatedGameDirectory $game -KitDirectory $kit -Out $freshDirectory -WithSettings`。需要 Developer 模式和同批解压的作者包。命令只申请 `riz.settings.changes`，不设置音量，也不记录音量数值。
- 在同一次游戏运行中，两版独立模组各收到一次初始通知，并在下一次完整采样中读到四个属性。已启用时重载被拒绝。停用后服务休眠，替换 DLL 再启用后服务标识改变。第二次停用后服务再次休眠。进程正常退出，启用记录哈希恢复。
- 设置 66、模块 62、游戏 97、Basic 和示例 21 项通过。受控原生接口测试中，20 个只读周期各读取四次，页面查找和写入均为零。打开或关闭设置页能更新观察者收到的描述，不触发曲库重读。该批仅验证读取。

### 作者包和 SDK 索引

2026-12-16 使用引用包生成能力目录，SDK 分发检查 16 项通过。索引包含 61 项声明和 77 个公开接口，覆盖独立常量 `BackgroundPlayCapability.Id`。与同版 Basic 游玩时保存的快照逐项比较，公开 ID 全部存在，快照另含内部本地局保护。未将预留的 `riz.practice` 计为可调用服务。作者包和独立 SDK 的引用包、索引和 API 文档分别逐字节相同。

- 逐项核对 Runtime 的 39 个文件和 Basic 的 45 个文件。两个 ZIP 相对上一批均只变更了能力查询脚本。在隔离目录完成安装 Runtime、升级 Basic、保留用户文件卸载和重新安装 Basic。
- 在新目录独立编译插件和曲包模板、六个示例、文档开头示例及 60 条服务查询表达式。检查了六份清单的声明顺序、SDK 范围、未知和预留项、包内容变化及运行状态隔离。仅编译示例不证明全部操作能在游戏中使用。
- 同版适配器和 SDK 实测四个作者示例。原版重试后《Pastel Lines》EASY 无输入失败，结算分数 0，100 个 Miss 与 100 对回调、100 个关联判定一致，无有效时间偏差，未认定正常通关。

### 新版游玩与换曲记录

- 使用同一套 `d1810160f9ef` 适配器和 `5e407765d9b1` 宿主，在《Pastel Lines》EASY 原版重试后停用探针，空框架和 Basic 分别测量 20 秒。空框架 31,636 次，最差窗口 P95/P99 为 0.0783/0.1284 ms，峰值 4.2828 ms。Basic 24,326 次，分别为 0.1095/0.3160 ms，峰值 20.0831 ms。两组 50 ms 以上回调均为 0。仅统计 `runtime/after-entry-total`。
- 2026-12-16 在隔离副本中运行双曲换曲测试。20 个不同局次各有一次开局、一次暂停和一次原版返回结束。20 次停用后三个模组的作用域、资源和服务视图都归零。第 5、10、15、20 轮工作集分别为 686、690、691、693 MiB，仍需更长观察。正常退出并核对启用记录哈希。
- 旧脚本在第 5 轮比较了不同时间点的资源数。新版保留启用回执时的原始值，再要求每个模组的帧回调计数都前进，连续两次跨过一秒更新间隔。每轮两次采样和跨轮比较都必须一致。20 轮中，查分和主题从启用时的 `1/3/1` 分别变为 `2/7/4` 和 `2/5/2`，快捷面板稳定在 `2/9/3`。没有合并此前中断的轮次，也未统计宿主就绪前退出的一次启动。

- 同版作者包独立创建《Tide Signal》曲包，在隔离副本两次启用、登记并选中。保护状态报告 `AllGatesInstalled=true` 和 `AcceptingNewRuns=false`。未发起本地游玩。

### 初版预览包与主分支验证

2026-12-15。玩家包来自 `40bca992` 的交付 ZIP。实测在隔离的 Steam 27110683 副本中进行，安装后逐项对照清单。`RizToolbox.Loader.dll` 的 SHA-256 前 12 位为 `3a33208333ee`，`RizToolbox.Adapter.dll` 为 `b89426e199ce`。示例源码与测试独立打包，更新示例不会替换宿主。该提交的 [Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/49324074228) 已通过。

| 《Pastel Lines》EASY 片段 | 采样次数 | 最差窗口 P95 | 最差窗口 P99 | 窗口内最高值 | ≥ 50 ms 次数 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 空框架 | 32,889 | 0.0738 ms | 0.1324 ms | 2.2776 ms | 0 |
| Basic | 25,673 | 0.1237 ms | 0.2405 ms | 19.4014 ms | 0 |

- 在原版 Retry 后停用两个探针，分别预热 8 秒、测量 20 秒，读取 10 个窗口。`runtime/after-entry-total` 只统计原版回调返回后的框架开销。慢调用用全区间计数差，最高值仅统计读到的窗口。恢复观察后仍在同局，新控制标识生效，没有重复开局、退出或暂停。
- 20 轮连续换曲一次跑完，20 个局次各有一次开始、一次原版自动暂停和一次返回结束。未将已经暂停的状态计作主动暂停命令。每次返回后停用三个模组，作用域、资源与服务视图均清零，启用后计数一致。最后一次快照前状态发布 253 次，失败 0 次，进程正常退出并原样恢复启用记录。第 5、10、15、20 轮工作集分别为 689、694、698、694 MiB。前一次测试在第 16 轮中断，已恢复配置，其数据未合入此次统计。
- 对照上一个同场景 20 轮测试，UI 发现日志由 4,357 条减至 21 条。没有实际覆盖时，零层颜色日志由 4,248 条减至 0 条。颜色 33、设置 60、游戏 97、模块 62、游玩 303、宿主 38 项通过。
- `scripts/diagnostics/Test-PreviewLifecycle.ps1 -GameDirectory $game -RuntimeDelivery $runtime -BasicDelivery $basic -Out $freshDirectory` 使用两个解压目录内的 `delivery` 文件夹。首次安装 Runtime、升级到 Basic、卸载、重装四项通过。保留修改过的配置、启用偏好和两个原版文件的哈希。独立安装恢复测试的 13 个失败场景通过。
- 作者包独立创建两个工程并编译六个示例，SDK 分发 15 项、Basic 与示例 21 项、命令脚本 38 项通过。示例测试覆盖重试后的迟到结算及重复结果、缺失计时单位和哨兵值。统计绝对偏差时按原生浮点秒比较，30、60、90 ms 均计入从该边界开始的区间。
- `scripts/diagnostics/Test-OfficialRetry.ps1 -WithSamples -FinishAction Result -IsolatedGameDirectory $game -Out $freshDirectory` 用同一局的原版结果核对实时面板、回调配对和判定统计，记录快捷键注册。加 `-RequireClear` 时必须同时有原版通关与有效偏差。11 项脚本测试只检查日志解析与拒绝条件。
- 同批作者包中的四个示例在《Pastel Lines》EASY 同局运行。重试后新局出现一次原版失败结算，实时面板与原版分数一致。100 次 GetJudge 调用前后全部配对，逐音符关联 100 次，100 个 Miss，没有有效偏差，四个区间都为 0。F6、F7 已注册，未按键。首次启动在宿主就绪前退出，未计入结果。

- 同一玩家包的标题页各采样 20 秒。空框架 60,586 次，最差窗口 P95 / P99 分别为 0.0662 / 0.1056 ms。Basic 43,842 次，分别为 0.0811 / 0.1102 ms。两组均未记录到 50 ms 以上的框架回调。LOCAL 探针登记并选中《Tide Signal》，停用再启用通过，未请求本地开局。
- [PR #166](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/166) 已合并为 `ae35f3c1`。文件树与已通过检查的 `5da950c0` 相同。主分支 Windows 构建已生成玩家包两份、SDK、作者包、验证包、官方谱命令行探针和 LOCAL 示例。

### 运行时修复

- 2026-12-14 修复了启用命令接受旧状态的问题。`waiting` 回执带有宿主处理命令时的版本，CLI 只接受同一会话的更新状态。临时文件占用只在后台重试发布同一份已生成的快照。宿主 38 项、命令发送器 38 项以及能力报告脚本通过，含未就绪、旧快照、宿主重启、缺少版本、锁定文件和单模组报告。
- 同日用 27110683 的隔离副本完成 20 轮跨场景回归。20 个不同局次分别收到一次原版暂停和返回，停用后作用域、资源和缓存视图清零，重新启用后三组计数为 `2/9/3、1/3/1、1/3/1`。最后一次采样前发布状态 289 次，写入失败为 0。原进程正常退出并恢复启用记录。该轮 Loader 为 `ef38d7755985`，Adapter 为 `ee5e4565fc74`，早于 UI 日志优化。
- 设置和颜色联合测试使用可控原版读写端、真实宿主和修改协调服务。覆盖高低优先级交换停用、外部改值、设置页消失和启用过程中抛错。闲置颜色不再逐个写入恢复日志。

</details>

<details>
<summary>此前各批次结果，按当时的源码和验证范围保留</summary>


- 2026-12-14 Basic 19、UI 与输入 115、SDK 10 项通过。SongBrowser 和 Theme 的作者项目复用 Basic 源码，声明与对应原模组互斥。开发包解压到独立目录后，两种新建项目和六种示例的 DLL、清单和压缩包检查通过。选曲只应在原版页面显式操作，详见[使用说明](Basic-plugins.md#查成绩和切换官方谱面)。
- 同日 SDK 的独立打包测试发现 NuGet 自述文件仍引用旧版本，已改为 1.8.0 并在工作流中增加校验。重新打包后通过 15 项，含两个独立上下文里的 20 轮提供者停用和恢复。消费者收到一次初始状态和每轮两次变化，旧代理均无法再次调用，订阅随消费者停用撤回。
- 选曲和宿主命令在原子替换状态文件期间可短暂重读，命令不重发。发送器 35 项、选曲 CLI 6 项、能力快照回归通过。

- 本机用 `./scripts/Build.ps1 -SkipTests -PackageKind Runtime,Basic,Author -Steam27110683GameAssembly (Join-Path $game GameAssembly.dll)`。安装前确认玩家包清单的 `targetSteamBuildId`。不上传游戏文件。V5 旧引擎候选包有独立限制。
- 2026-12-13 第一批离线回归通过 SDK 10、Basic 17、模块 60、游戏 94、数据 30、设置 58、UI 与输入 113，共 382 项。另通过 `Test-RizCapabilities.ps1`。只在旧宿主快照上检查报告格式，不据此签署新版实测。
- 2026-12-13 在上述版本上复核控制器、暂停菜单和结算字段。入口地址与方法签名不变。继续逐方法核对加载模块、元数据和返回类型。启动时校验 Windows 只读文件句柄，在同一进程复用指纹，停用后不缓存可变文件。模块、Hook、游戏回归 62 + 216 + 94 通过，解决方案编译 0 错误。
- 隔离副本实测 `scripts/diagnostics/Test-OfficialRetry.ps1 -IsolatedGameDirectory $game -Out $freshDirectory` 通过。需 Developer 模式、Basic、official-play 和 official-control 两个测试插件。原版《Pastel Lines》EASY 暂停后 Retry，旧局只出现一次明确结束，新局为同谱不同 ID，计时走到 18.126 秒，进程正常退出。第一轮在异步日志刷出前读到了状态文件，脚本已改为有界等待。测试版 Adapter SHA-256 为 `0b65d04e702dddfde48feed6c52ef13a5543dbbbcd43f0a120c2fee324341df3`。Back 和 Skip 此轮仅确认注册。
- 2026-12-13 第二批离线通过游戏 96、模块 62、数据 30、运行时 403、玩法 303、控制信箱 32、命令发送器 33 个场景。四个外部项目使用独立包缓存编译。用 `-WithSamples -FinishAction Back` 和 `Skip` 分别跑同谱重试。两个终止动作均只产生一次匹配旧局的结束事件。原版 Back 验证了请求和后续 Update 的终止变化。Adapter 指纹 `bcb802cde46fc0e4e6c744f4a23d6287e41ecaa8890a9b79cda0603fd0cbea4d`。
- 同日把旧跳转所需的六个 Stop 监听移出普通判定启用流程。保留 Hold 开始、迭代和失去局次时的清理。在相同隔离游戏运行四个样例，判定模块启用从 800.6 及 961.8 ms 降至单次 101.0 ms，不能用作稳态帧耗时结论。`-FinishAction Resume` 实测同局暂停并恢复，重试后原版时间推进至 18.144 s，完整捕获第一对判定调用，F6 和 F7 注册成功。Adapter 指纹 `2aa6012b6ec1fae51ae1373d568217ad2697ca0c2c03c212e840f8d3460423ff`。相邻版本的动作记录分别保留。
- 同一 Adapter 上以 `-FinishAction Result` 测试未操作的《Pastel Lines》EASY。重试进入新局，100 个 Miss 对应 100 次关联判定，无有效时间偏差。原版结算为失败，SDK 只关联一次，进程正常退出。未由此认定正常通关或实打偏差已通过。
- GitHub 构建使用 `-Steam27110683Profile -PackageKind Runtime,Basic,Author,Validation`，不分发游戏二进制。两个生成的原生头文件都已与本机指定原版文件的生成结果逐字节核对。独立解压作者包后验证创建插件与曲包、首次部署、重复部署保护和 13 个示例的压缩包内容。
- [Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/49087541364) 已验证 4c5bddfe 的目标版本、玩家包、验证包、SDK 和外部作者包。后续提交以相应检查为准。
- 2026-12-13 在隔离游戏的 GameStart 用 `scripts/diagnostics/Test-FrameworkSoak.ps1 -IsolatedGameDirectory $game -Out $freshDirectory`。需已启动过一次的 Developer Basic 副本，关闭验证插件和游戏进程。脚本备份启用配置，收尾后恢复。禁用全部模组和只启用 Basic 各测 30 秒，均排除启动和切换，观察 15 个 2048 次调用窗口。数据来自 `runtime/after-entry-total`，只含原版调用返回后的框架开销。慢调用取累计计数差，包含窗口间的样本。Adapter SHA-256 为 `31b70189949857cb1f4d31f9dec1d1d10c326ce5ec817477bafcb5a724fca98a`。
  - 空框架 96,181 次，最差窗口 P95 / P99 为 0.0717 / 0.1045 ms。Basic 66,958 次，为 0.0861 / 0.1385 ms。两个区间均无 ≥ 50 ms 调用。Basic 每次 managed-update 平均托管分配从 19,856 降至 6,416 字节。
  - 20 轮 Basic 停用后，作用域、资源与缓存服务视图均清零，启用后资源数稳定在 5 / 3 / 3。进程正常退出，启用配置逐字节恢复。性能 18、UI 与输入 115、核心 27 项通过，解决方案 0 错误。此测试未切换场景。
- 2026-12-13 `scripts/diagnostics/Test-ManagedReload.ps1` 在隔离 27110683 上用作者包创建两版同清单插件。进程 40488 先拒绝活动实例重载，经停用、替换 DLL、重载、启用后收到新版标记，两个标记各一次，再次停用并正常退出。测试安装已移出，启用配置哈希恢复。首轮脚本遇到状态文件替换窗口，现仅重读缺失的状态，不重发命令。Loader SHA-256 为 `85f5df0cd317548b7c5f70782949644fdda3620672f9493f347d2e63be6e8ab5`。宿主 36、包加载 24、发送器 34 项通过，覆盖损坏文件、清单漂移和非开发会话拒绝。
- 2026-12-14 使用 `scripts/diagnostics/verify_local_steam_profile.py` 比较两个固定版本。除方法地址外类型声明与字段偏移相同，75 个入口中 40 个移动，另核对 2 个共享地址、12 个调用位置和 7 段方法体哈希。音频与内容 1089 项通过，随后补充作用域撤回断言并重跑相关 4 项，UI 与输入 115、模块 62、Hook 216、运行时 403 项通过。
- 2026-12-14 使用 `scripts/diagnostics/Test-LocalCatalog.ps1 -IsolatedGameDirectory $game -KitDirectory $kit -Out $freshDirectory` 实测，Adapter 哈希为 `da59759a2a78108803ea6299d9881758251ac629cb692ff98397fcc23eff6bc3`。进程 38588 通过 SDK 登记并选中《Tide Signal》，仅启用场景和三个目录相关模块。进程 40300 加 `-ProbeProtection` 后报告五个保护入口已安装，未接收新局。两次均停用再启用，游戏退出码为 0，配置哈希还原。首次启动 Steam 时提前退出的一次未计入通过。
- 早期候选在原版选曲页被拒绝，普通构建缺少引擎启动验证。当前 `CheckPlaySupport()` 和请求均返回 `OperationUnsupported`，无需进入选曲页试错。`-RunSong` 专用于验证具备该条件的独立候选，只有取得对应单局结算并核对官方成绩摘要才算通过。
</details>

- 使用原版开局、暂停、继续和重试。变速须显式选择 `--riztoolbox-playback-rate` 并确认当局就绪。任意跳转搁置。未验证的写入操作保持关闭。
