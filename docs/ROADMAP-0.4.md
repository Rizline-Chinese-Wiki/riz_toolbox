# RizToolbox 0.4.0 开发清单

**开发预览 · Windows x64 · Steam 27110683 · SDK 1.8.0**

[安装和更新 Player](Player.md)　·　[用 Creator 做第一个模组](../templates/author-kit/README.md)　·　[SDK 参考](SDK.md)　·　[RC271 验收](validation/steam-27110683-rc271-player-creator-20270102/README.md)　·　[截至 RC263 的记录](validation/steam-27110683-through-rc263.md)

**RC271**　Player、Creator、交付类型、隔离升级和带前台守护的两轮连续 LOCAL 曲目流程已按同一源码提交重新验收。旧的无前台守护运行曾因启动失焦触发原版自动暂停，已归档为测试夹具问题。当前连续换曲和 1 轮 Player 启停离线流程通过，真实 Steam UI、实际切窗和正式版本升级路径仍未闭合，见 [RC271 验收](validation/steam-27110683-rc271-player-creator-20270102/README.md) 和 [Player soak](validation/steam-27110683-rc271-player-creator-20270102/player-soak-r1/README.md)。

**升级提醒**　随包模组已重编。第三方模组如果引用旧预览版 SDK 程序集 `1.0.0.0`，宿主会单独拒绝加载并提示重编。玩家可向作者获取新版 ZIP。作者请同步更新模组和依赖，参阅[操作结果与错误处理](Operation-errors.md)。

## 本版能做什么

| 你想做什么 | 从这里开始 |
| --- | --- |
| 管理模组 | 从主菜单或选曲页打开「设置 → 模组」。可以查看已安装项目和本地内容，安排导入、更新或卸载。[操作说明](Player.md#在游戏里管理模组) |
| 游玩自制谱 | 用标有「本地游玩」的 Player 导入单曲 ZIP，打开「开始 → 本地谱 → 选曲 → PLAY」。在原版结算页重试或返回，本地成绩独立保存。[曲包说明](Player.md#本地谱怎么开局) |
| 暂停或重试 | 启用游玩快捷键后，按 F6 暂停或继续，暂停时按一次 F7 重试。重试中断的局不生成成绩。超过 30 秒仍只见气泡，请保留[同一次的诊断编号](Player.md#排查-f6-和-f7)。 |
| 查分或分析判定 | 选中官方曲目后点「查分」。启用判定分析后，在结算页看 Fast / Late，或到[上局判定](Player.md#查看上局判定)看详情。 |
| 制作内容 | 用 Creator 建立[多难度曲包](../templates/author-kit/guides/Content.md#用自己的音乐制作三难度曲包)或[无代码主题](../templates/author-kit/guides/Content.md#不写代码制作主题)，将 ZIP 交给玩家。 |

## 平台重构

Player 安装运行时，Creator 提供 SDK、模板与调试工具。官方模组和第三方模组共用同一套公开接口。下表记录已实现的范围，历史实测和本次验证分开保留。

| 阶段 | 已实现 | 发布前还要核对 |
| --- | --- | --- |
| 启动与安装 | 单一宿主、备份和恢复，Developer 模式可加载 be.789 的三个只读示例 | 普通玩家环境全新安装、升级、卸载和还原 |
| 开发体验 | 统一清单、强类型上下文、13 个 SDK 示例和[作者命令](../templates/author-kit/guides/Development.md#用-riz-创建验证和部署) | 新作者独立试用、确认结算位置及排版 |
| 原版界面 | 设置菜单、查分、本地曲卡、原版结算和返回 | 手柄导航、异常项详情、返回时旧曲卡是否闪现 |
| 随包模组 | [9 个模组](Player.md#随包模组)，可独立配置，依赖项由宿主检查 | 非零成绩逐难度对照、真人 Fast/Late 与偏差单位、实际切窗 |
| 进阶开发 | [开发面板](../templates/author-kit/guides/Diagnostics.md#打开开发面板)、原版回调、依赖和冲突诊断 | F10 和实机布局、Unity 类型绑定、第三方原生扩展与成绩隔离 |
| 内容与发行 | 单曲与主题 ZIP、Player 和 Creator 成套构建 | 连续换曲后的内存增长、音画与帧耗时 |

**当前优先级**　减少开局、重试和返回的等待，复查换曲时的内存和句柄变化。连续 21 局观察到的约 103 MiB 进程私有内存差异尚不足以认定泄漏，资源计数已回到基线，下一步先做隔离分配剖析，再决定是否优化退场验证。变速须显式选择 `--riztoolbox-playback-rate` 且当局已就绪。任意时间跳转和在线模组商店暂缓。

## 怎样判断某项能力能否使用

在 Creator 目录执行 `.\riz.cmd doctor --capability riz.gameplay.controls` 查看声明、版本限制和示例。运行时还要核对场景、模组声明和当前服务状态。详见[原版能力目录](SDK.md#查找原版能力)。

## 开发时查看现场

Developer 模式可以在游戏中打开开发面板。在仓库目录执行 `./scripts/Get-RizCapabilities.ps1 -GameDirectory $game -Overview` 读取当前游戏已写出的状态。对比版本时请保留游戏指纹，并在相同场景和模组组合下比较。

## 构建与验收

[本轮实测](validation/steam-27110683-creator-song-cycles-20261231/README.md)覆盖教程模组和 21 局交替游玩。相同长谱和插件状态下，第 19 局比第 3 局多占约 103 MiB 进程私有内存，仍需定位原因。另见 [Player 的安装恢复、模组启停和标题页耗时](validation/steam-27110683-lean-judgements-20261231/)。

### 给玩家和谱师的曲包示例

从 [Player 的本地谱说明](Player.md#本地谱怎么开局)开始。测试曲目使用 Tide Signal / Easy。开发者可参考[曲库示例](../templates/author-kit/samples/LocalLibrary)。

### Steam 27110683 的 LOCAL 试玩包

维护者可参考[本地游玩版打包流程](Install-V5.md#打包本地游玩版-player)。请将开发验证环境和正式 Steam 安装分开。

### 用 SDK 测试自制谱的返回和重试

使用 [Test-LocalCatalog.ps1](../scripts/diagnostics/Test-LocalCatalog.ps1) 在隔离副本中分别测试排队重试、暂停重试、结算重试与返回。比较 `catalog.json` 内的 `observedLatencyMs` 和各环节耗时。后台确认新局、HUD 出现和音符开始移动需要分别计时。另用 [Test-FrameworkSoak.ps1](../scripts/diagnostics/Test-FrameworkSoak.ps1) 检查稳态和连续换曲。

[测试参数及日志解读](validation/steam-27110683-through-rc263.md#用-sdk-测试自制谱的返回和重试)　·　[历史验证目录](validation/)
