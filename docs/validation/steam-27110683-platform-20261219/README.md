# 平台重构验证

## BepInEx 6 IL2CPP 与 SDK 模组共存

在 Windows x64 仓库根目录运行以下命令，输出目录需为新路径。

```powershell
./scripts/Prepare-Dependencies.ps1
./scripts/Test-BepInExCoexistence.ps1 -OutputDirectory ./artifacts/compatibility-check
```

本轮使用仓库锁定的 BepInEx 6.0.0-be.789 和框架 0.4.0。同一个进程内，RizToolbox 使用正式的包加载器、PluginHost 和 EventHub。三个单独编译的 BasePlugin 由 BepInEx 自身的 LoadPlugins 发现、排序和加载。配置路径必须先于 IL2CPPChainloader 的首次访问设置。只扫描明确的 Community 子目录，避免扫描宿主实现或重复执行启动钩子。

| 独立进程 | 结果 | 覆盖 |
| --- | --- | --- |
| shared | 12/12 | 配置值 23、依赖顺序、重复启动拒绝、20 轮场景与开局事件、异常隔离、独立停用 |
| missing | 10/10 | 移除提供方后只有依赖者跳过加载，其他插件保留回调 |
| wrong-root | 4/4 | 拒绝外部目录和包含宿主的父目录，检查发生在配置和插件初始化前 |

共 26 项。事件来自测试发布，程序路径为无可执行内容的占位文件。未运行游戏，未初始化 Unity 绑定，未测试第三方原生代码。验证项目不改变现有玩家启动方式。原型不代表所有 BepInEx 插件可用。兼容会话释放事件订阅后仍保留加载器实例，替换第三方代码需要重启。

## 强类型作者入口和原版结算扩展

本轮只测离线宿主与游戏场景资料。Steam 27110683 的 InsideLevelResult.early 和 late 为 Int32，偏移 0x48 和 0x4C。只有原对象类型与两个字段布局都相符、计数均非负才生成 Timing。官方结算和独立结算各自从所持有的原结果复制。

level7 对应 LevelOver。BottomCanvas/ShortcutHint 下的 BackButton 与 RetryButton 均为 186 × 66，左起位置 80 和 286。运行时测量两个按钮间距和右侧 Content 占用，模板取 RetryButton/Text，沿用 Text 的字体，关闭副本上的语言加载和射线拦截。未在真实游戏确认布局、缩放、输入或读数。

- SDK 10/10、Core 28/28、Hosting 25/25、UI/Input 136/136、Basic 21/21。
- AudioContent 首轮 1138/1144。6 个原生集成用例因未提供原生夹具未运行成功。用本次源码编译 InitializationAbiFixture、JudgeContext，指定配套的 dobby.dll，单独重跑这 6 个用例全部通过。
- 用本次生成的 SDK 1.8.0 在仓库外构建 TimingReport 和 JudgementAnalysis。解压两个 ZIP，加载实际入口和清单。TimingReport 经 20 次受控结算、切场与释放，注册区为空时无窗口，未知计数和零计数分开处理。另用有私有依赖的非热重载模组验证 20 轮启停和可选能力撤回。

构建后的 Creator 包可用以下命令复测。测试目录需为新路径，使用对应源码的 Release 测试项目。

```powershell
./scripts/Test-AuthorKit.ps1 -ArchivePath $zip -OutputDirectory $out
dotnet run --project tests/RizToolbox.UiInput.Tests -c Release -- --creator-result-packages "$out/result-packages"
```

## Creator 命令与交付

从当前源码生成 Steam 27110683 Runtime、Basic、Author 内部组件和 Creator。使用外部临时目录中的 Creator 检查第一篇教程、普通模组、无代码单曲、九个独立样例、版本和目录拒绝、已有本地曲目保留。用同一版 SDK 与 Steam 27110683 的 GameAssembly 文件副本核对 doctor 和 install，目标目录只新增独立模组清单与 DLL。主机不存在时 dev 拒绝替换文件。

Creator.Tests 的七个重载用例在真实临时文件上模拟宿主回执。分别检查启用、停用、拒绝后恢复、超时保留备份、启用和停用失败、外部写入保护。第八项检查使用独立 TimingReport 产物安装两次，第二次拒绝且保留原件。实际 Developer 会话的端到端监听、游戏画面和连续换曲仍待验证。

```powershell
dotnet run --project tests/RizToolbox.Creator.Tests -c Release -- "$out/result-packages/sample.timing-report"
```

## Player 单文件与 Creator 交付

目标为 Windows x64、Steam 27110683、Player 0.4.0、SDK 1.8.0。Player 使用现有运行时组件、固定的 be.789 依赖、同一次 Creator 构建的托管模组。清单将每个相对路径绑定到 SHA-256，启动组件和运行时文件均来自锁定的输入。Creator 引用的 SDK 实现与 Player 的 SDK DLL 逐字节相同。

在仓库根目录打开 PowerShell 7.2+，安装开发依赖后执行以下命令。选择全新的输出路径。例子使用不包含游戏文件的固定配置。

```powershell
$d = Join-Path $env:TEMP ("player-" + [guid]::NewGuid().ToString('N'))
./scripts/Build.ps1 -SkipTests -Steam27110683Profile -PackageKind Runtime,Basic,Author -DistributionOutputDirectory "$d/dist"
$kit = ./scripts/New-AuthorKit.ps1 -DistributionDirectory "$d/dist/author" -OutputDirectory "$d/creator"
./scripts/Test-AuthorKit.ps1 -ArchivePath $kit.ArchivePath -OutputDirectory "$d/external"
$app = ./scripts/New-Player.ps1 -DistributionDirectory "$d/dist/basic" -CreatorDirectory "$d/creator/kit" -SampleDirectory "$d/external/sample-packages" -OutputDirectory "$d/player"
$mod = (Get-ChildItem "$d/external/sample-packages" -Filter 'sample.timing-report-*.zip').FullName
dotnet run --project tests/RizToolbox.Installation.Tests -c Release -- $app.BundlePath - $mod "$d/external/creator projects/packs/my-song.zip"
& $app.Executable --self-test "$d/smoke" $mod | Out-Null
if ($LASTEXITCODE) { throw "Player startup check failed." }
Get-Content "$d/smoke/verification.json"
```

本次隔离验证使用了 218 个载荷文件和 6 个独立模组。安装检查 41/41。真实游戏程序集的本地副本仅用于校验安装条件，临时目录中的 `Rizline.exe` 是文本标记，没有运行游戏。CI 用短横线代替私有游戏文件，复用同一文件事务。

- 通过 Steam 多库查找、版本不匹配拒绝、路径和压缩包异常检查、安装中途失败回滚、升级和修复。查看旧开关配置不会触发写盘迁移。
- 使用临时 be.789 标记环境验证备份、再次升级后保留原备份、备份损坏时停止、卸载还原和外部改动保留。原脚本安装器的 13 项中断恢复测试通过。
- 使用实际 Creator 生成的独立模组和单曲 ZIP 验证导入、启用、同 ID 拒绝、同曲自动编号、卸载保留用户内容。安装器读取元数据和程序集引用，未实例化任何导入模组。
- 通过成品 EXE 的内嵌文件校验、独立模组检查及两种窗口大小的离屏绘制，覆盖未安装、已安装、运行中、未知版本和中断恢复状态。没有发起 Steam 或游戏启动。

当前 Player 采用常规运行时。尚未将候选 LOCAL 引擎或 BepInEx 兼容链加载进正式启动路径。上述结果不代表同局运行、用户输入或性能验收。

## 迁移前的旧插件检查

框架 0.4.0，SDK 1.8.0，Steam 27110683，Windows x64。运行前准备仓库锁定的 be.789 依赖。

```powershell
./scripts/Test-BepInExCoexistence.ps1 -OutputDirectory ./artifacts/inspect-legacy
dotnet run --project tools/RizToolbox.Creator -c Release -- doctor --bepinex ./artifacts/inspect-legacy/BepInEx
```

- 兼容原型三个隔离场景 26 项通过。新增离线检查 18 项通过。三个普通入口、六个带游戏类型引用的入口、一份重复插件和一个损坏文件共 11 行。识别 10 个入口，9 行提示问题，6 行需要匹配的游戏类型。未在默认加载上下文中引入 BepInEx，未加载待检查插件，未创建配置或缓存。
- 使用校验过的 [be.789 属性读取逻辑](https://github.com/BepInEx/BepInEx/blob/6cea286d204eb3754d3b8363a5a1fd6640164a49/BepInEx.Core/Contract/Attributes.cs) 读取直接继承 IL2CPP BasePlugin 的顶层入口。只读 DLL 声明。文件限 32 MiB，插件树限 4096 项。无法识别的文件单独显示。不会通过插件路径查找外部引用或加载原生库。未实现完整的 Unity 绑定或第三方插件实机运行。
- 从本批源码构建 Runtime、Basic、Author、Creator 和 Player，以独立目录验证九个作者示例。仅保留 EXE 的自检与 Creator 报告逐项一致，错误核心版本被拒绝。主窗口和旧插件弹窗分别通过两种尺寸的布局检查。
- 安装验证 50 项通过。在临时目录使用 27110683 的 GameAssembly 文件副本和不可执行的 Rizline.exe 占位文件。核验 be.789 原版 Doorstop 配置、代理库、版本文件、IL2CPP 入口、Dobby 和 CoreCLR 文件的迁移与卸载还原，保留插件和用户配置。未启动游戏或修改实际安装。
- 本地候选 EXE 的 SHA-256 为 `60c81337c13bf0e621f2adaa173f665fb26d6f5c9e0eb720684b44eaa8a9609d`，内部 player.zip 为 `e6046e494aa561e9741aa19e9fd861f4fd267cb388207ec6b6251a9a5018c3d5`，Creator 为 `096434f472fa53df878961e79d251dc0f286b267612d1eb844fe642f4b3a158a`。仅用于本次本地构建的身份核对。

## 原版选曲页查分与作者按钮

Steam 27110683，框架 0.4.0，SDK 1.8.0。Player 随包提供七项模组，Creator 提供十个独立示例。查分包只引用 SDK，独立编译得到的 DLL 和清单与 Player 内的对应文件逐字节一致。

- 原版来源为当前 LevelListControl、LevelLoopList、LevelCardControl 和 Level.chartInfos。使用当前版本的 MusicInfo、ChartInfo、LevelDifference.bestScore 和 BestScore 声明，在首次点击时核对类型与字段，复用已有成绩复制函数。单独读取 Play 状态不要求成绩绑定成功。
- 与原版选曲及本地曲库共用的窗口、按钮和输入回调仍由 UI 服务管理。查分未请求全曲库服务。已有本地列表占用时不读官方成绩。
- UI 与输入 140 项通过。包含挂点延迟、场景迁移、按钮重建、重复注册、跨线程、服务过期、不同曲目的成绩串用、缺失记录和真实零分。
- 从独立 Creator 解压目录生成 ZIP，加载其中的 `riz.song-scores`，以真实 PluginHost 和替代 UI 后端完成 20 轮启用、点击、关闭或停用。每轮读取一次，普通导航调用为零，未注册全曲库服务。还需实机验证原版标签排列、键鼠和手柄。
- 安装与恢复 50 项通过。仅带 EXE 的正常自检通过，变更核心库的测试环境被拒绝。Player 的 220 个安装文件指纹为 `73a59e56ed31974ec791b6190a9ad7ac4c146da59710bdbd7a4d08ec07eb47ff`。本地 EXE 的 SHA-256 为 `3d72ee0bf113c4bb64339127b8a525bdb4bee5f618357aa17123c8c57cb75698`，内部 player.zip 为 `9b314f1f89e03d44d0e05aa9a459dd79e035d5323338581172a6978629e397ae`，Creator 为 `0c7467538617e3ea9324f9d2ef3ea435832b4979cf6bd537e072e2c4b101bfff`。

## 原版设置入口与模组管理

Steam 27110683，框架 0.4.0，SDK 1.8.0。Player 提供八项模组。Creator 由 SDK 引用程序集生成 62 项能力、79 个公开接口，独立构建 11 个示例。

- `scripts/diagnostics/check_stock_local_ui.py` 核对同版六个文件。序列化的 LevelListControl 指向同画布下默认隐藏的 Settings。Setting 下的四个页签都带有 60 单位高的 Text 和 Button。DiscTabItem 预制体没有持久点击事件。双按钮原版弹窗的正文尺寸为 700 × 250，保留原有取消和确认动作。
- UI 与输入 148/148。覆盖确认前后状态、取消、重复请求、换场景、停用请求方、依赖停用与恢复、缺少能力时等待、保存失败和未知入口。菜单提交后先释放焦点和行，再通知调用方，允许下一页复用同一 ID。
- 将独立 ZIP 解压到隔离目录，以 `--creator-manager-package` 运行四个页面，20 次确认切换均读回 activation.json。每次返回后管理模组均为 1 个作用域、6 个托管资源和 3 个服务视图。确认时卸载管理模组不改变目标。`--creator-score-package` 的 20 次启停也通过。两个 ZIP 的清单和 DLL 均与 Player 字节一致。
- 隔离安装与恢复 50/50。仅带 EXE 的布局与环境自检通过，修改过核心库的测试环境被拒绝。未安装到 Steam 目录，未运行真实游戏。此处不证明 Unity 运行时位置、手柄导航或连续换曲表现。
- Player 222 个安装文件的指纹为 `88b7c80b54969723121af9f8538bdf240a5155bee08ce3c355088410dc7be6d3`。本地 EXE 的 SHA-256 为 `9555bc78e1e9c84666d4f5c1fdeea93ac286330feab84ff25dcfc95bab5791d0`，内部 player.zip 为 `e5d39b723d0abe81d645addfa4d04d4106df487d542ec60b053ce1455d09e547`，Creator 为 `2ccbdc5917133c745b5b3174addd648c1823701c4b72468c66e3347c1c6119be`。

## 无代码主题包

- 同一次 Steam 27110683 构建生成 Player 与 Creator。解压后的 Creator 独立编译 11 个示例。`riz new --template theme` 生成的纯色和带图主题分别完成检查、打包。拒绝不支持的版本、重复属性、目录越界、缺图和额外 DLL。
- 视觉资源 98/98，基础模组 21/21。通过真实 PluginHost 和受控后端验证 20 次切换、内置字体与 PNG、缺失及同名目标、恢复和服务撤回。主题通过已有资源协调和场景作用域提供，未验证实机控件的匹配与外观。
- UI 与输入 148/148。独立管理模组验证四页、20 次启停和主题切换。列表打开后重启提供方，旧选项未修改新实例。返回后管理模组保持 1 个作用域、6 项托管资源和 4 个服务视图。独立查分模组通过 20 次启停。两者 DLL 与清单均和玩家包逐字节一致。
- 隔离安装与恢复 61/61，含 Creator 命令行安装、导入中断后恢复、同名不同 ID 保留、拒绝覆盖同 ID、卸载保留用户数据。单 EXE 验证通过，已改动的 be.789 文件被拒绝。未向 Steam 目录写入或启动游戏。
- Player 8 项模组、222 个安装文件，指纹为 `adf130f1defc358163c2e64c48163dacc9cc330e92d8fe5e75e80a285946c764`。本地 EXE 的 SHA-256 为 `4c828247643ba5e716818e4bbee1ae6e112d011d25f88dbe80d354db2f883108`，内部 player.zip 为 `1f00f6dd0a1418fe6a68e5f20d77edace680df8601faa08e95ac4a1bbd618a64`，Creator 为 `3dac2d9299661611b1a6916d1c49a346496e13c8039ea281c55fd0fd8f2611b4`。

## 原版设置中的模组开关

- Steam 27110683，Creator 由公开 SDK 导出 62 项能力、80 个接口，独立编译 11 个示例。管理、判定分析、查分三个独立模组的 DLL 和清单逐字节匹配 Player。
- UI 与输入 152/152，基础模组 21/21。两个模组可以使用相同选项 ID。20 次确认切换均读回磁盘值，旧快照不可复用。切场景、撤回、停用、取消、错误线程、伪造标签、损坏或外部改动配置、写入失败都未改变当前开关。
- 独立管理模组通过四页菜单、开关保存和取消、主题切换以及 20 次启停。判定分析可在停用后保留「不显示统计」，重新开启后下一份结算显示 Fast 7、Late 3。基础 TimingReport 的 20 次结算挂载与释放通过。查分 20 次启停通过。
- 安装与恢复 61/61，单 EXE 自检通过。使用真实 PluginHost、替代 UI 后端和隔离安装目录。未运行游戏，原版按钮位置和手柄仍需实机核对。
- Player 8 项模组、222 个安装文件，指纹为 `00e7f5d0c28a3cd9ee1d0571a664543fbd2b11317bbfeedef692ca8cd30132cc`。本地 EXE 的 SHA-256 为 `c8690f412608eeceac1660505d4fc00c7c628c0bedcbf57ed146e860c95a94de`，内部 player.zip 为 `6751b65a856616f8d6711be07c31fbf851375506166df3990d5093cd943b9c38`，Creator 为 `83f25a6404c83647d3f53df99ef4187281dad88260fecc5604b58f9c5dc1d97b`。

## Player 统一安装本地游玩组件

- 重新编译 Steam 27110683 的六个托管组件，校验启动许可、原生组件和工作区源码，确认与普通构建的 SDK、游戏配置相同。构建核对 16 个运行时文件，未包含任何游戏程序或引擎验证目录。两次打包的内部 ZIP 摘要一致。
- 启动协调 28/28、对象归属 10/10、组件发布 8/8、音频与本地内容 1144/1144、模块 64/64。两个隔离映射进程验证 CLR 启动接管。原生验证记录按同一文件指纹复用。构建有生成文件的可空标注和测试字段告警，无错误。
- 普通 Player 安装测试 63/63，LOCAL 安装测试 71/71。覆盖三份游戏文件指纹、普通版升级、中断回滚、旧组件被改动、禁止静默降级、离线导入与卸载。两种单文件 EXE 均独立完成自检。随包的启动声明只表示选择本地游玩，不能代替真实引擎许可或成绩隔离检查。
- UI 和输入 152/152，Creator 外部构建 11 个示例，管理、查分、判定分析和本地曲库的清单与 DLL 均与 LOCAL 一致。只验证隔离环境，未启动游戏，正式游玩、手柄和实际结算仍待复测。
- Player 8 项模组、224 个安装文件，指纹为 `165ded1fa924bab3245946cfefb6d764424691d3401ecf361f40998979684102`。本地 EXE 的 SHA-256 为 `9bafc0a596ef6f0499694017a5d6821aa3353792aff7120f025e5ee47d219731`，内部 player.zip 为 `6ec0e20122c2a902c675fb06fa71603f32f6589379dc5e16e38324aeb23c17de`，Creator 为 `b410b7f370eb635a466fd200c18348e22a630f8fe5da79bb350be24b7e65eee9`。

## 练习工具与精确本地局次

- Steam 27110683。仅当当前控制器、谱面信息和本地会话仍归本局所有且未发生结算、撤回或退出时才提供 `LocalAttempt`。复制到 `RequiredLocalAttempt` 的命令在提交和实际调用前重新核对。没有记录时练习模组不请求控制，其他普通控制不受影响。
- 最初的暂停准备故障注入只覆盖变速分支。改用真实的暂停准备位置后，保护撤回能拒绝排队和提交前的操作。独立模组首次重复暂停暴露了已释放租约滞留，改成每个服务视图登记一次清理，额外执行 100 次申请释放并检查不同作用域不能相互取消。
- 未提供原生测试库的初次整套检查为 274/305。按 CI 重新编译 PlaybackOwnedFixture 并指定路径后，播放控制 305/305、来源 15 个场景 186 项检查通过。引擎协调 28/28、归属 10/10、发布 8/8、音频与本地内容 1144/1144，两个隔离启动进程通过。
- UI 与输入 152/152，12 个独立示例。加载 Creator 产出的 `riz.practice-tools`，用真实 PluginHost 和 GameplayService、受控判定与控制器执行 20 次重启及 42 次原版暂停操作请求，资源保持 1 个作用域、5 项清理和 3 个服务视图。验证官方谱、未关联音符、计数不变、错误场景、重复回调和停用取消。五个独立模组的清单与 DLL 和 Player 一致。
- 普通版安装 63/63，LOCAL 71/71，两份单文件 EXE 自检通过。未运行游戏，实际判定触发和原版暂停菜单仍待实机验证。
- Player 9 项模组、226 个安装文件，指纹为 `f3d230c644fbcecdf96d70d7556889db3359662ec1d86188892907163effd104`。本地 EXE 的 SHA-256 为 `bee8fab04d3e392c49d964257d44682eb9a0a2337f26d3569bc130a5253fe235`，内部 player.zip 为 `b58f869c17d11e51f9b64a6bfb6709d394c812edd0e32ae27bdb0cf5922de447`，Creator 为 `a08e5c9f563da18c0c1735f956ebd8c0e522edde3da4ea4c35fefef4d49b422a`。

## Creator 开发面板与配置恢复

- 独立 SDK 示例 DeveloperPanel 只由 Creator 安装。多次读取复用同一份宿主快照。宿主 39/39，普通模式、配置错误及启用验证插件的环境均不会加载开发面板。SDK 生成索引核对 63 项能力、81 个接口、62 条查询表达式。
- 首次测试暴露选曲设置入口与面板使用了同一个窗口 ID。修复后从 Creator ZIP 加载独立模组，核对七页、无快照提示、F10、设置页入口、事件尾部 32 条截断和 20 轮切场景重建。使用真实 HookDispatcher 与受控 UI 后端，离开事件页后 6 项订阅归零。收起后保持 1 个作用域、11 项清理、4 个服务视图。UI 与输入 152/152，13 个独立示例通过。
- 开发面板安装检查 58/58，覆盖五个写入点分别中断、外部修改保护、重复开启、关闭、升级、卸载和恢复自定义配置。隔离游戏目录使用 Creator 命令实际开启和关闭，普通版本安装 65/65，LOCAL 73/73，两个单文件 EXE 自检通过。
- 六个组件重新编译及两个隔离映射进程通过。音频与内容 1144/1144。未执行游戏，F10 与原版设置按钮的实际位置和输入、Unity 绑定和完整实机回调仍待验证。
- Player 9 项模组、226 个安装文件，指纹为 `5120f7d286e2368a67e4e71ea235a0b464e3ec6700e9b09af069ac105b9b4774`。本地 EXE 的 SHA-256 为 `aab569702851860d384112dfd781e1fd3fd62aae5ddc3ba7a0657517e7180375`，内部 player.zip 为 `838431b762bcdd3b060262fe4a2bca0bb9b91e84de98e698601ac1e0d2d7a4e3`，Creator 为 `b1cd22c906cc90ac84f6b8af328600db40a9bcca1725e420893c2551fe3ff317`。

## 本地收件箱与游戏内待办

- Creator 与 Player 共用本地目录服务。使用独立发布的管理模组，在受控原版菜单后端验证按需打开收件箱、取消确认、提交导入、更新和卸载、三次撤销与停用清理。管理模组 20 次切换、界面与输入 152/152、开发面板 20 轮和配置恢复 58 项通过。
- 64 项安装与目录检查覆盖同尺寸 ZIP 被换、已安装文件被改、依赖不满足、更新及卸载中断恢复，以及保留停用选择和模组数据。导入只登记安装器接管的新模组，旧手动目录不自动认领。单曲使用原有同名保留流程，成功后单独撤回待办。
- 本次快照 Audio/Content 1144/1144，六组件及两个隔离映像进程验证通过。常规与 LOCAL 的全包安装分别通过 68 和 76 项。在隔离目录复核 Creator 命令、单文件 EXE、两种待办窗口尺寸、三个同名曲目与五个模组的独立 ZIP 内容。Creator 索引为 64 项能力、82 个公共接口和 63 条查询表达式。
- 未启动游戏，未验证实际原版界面。收件箱只接收本机文件，安装器需在退出游戏后逐项确认。
- Player 9 项模组、226 个安装文件，指纹为 `5187a56295a9ffaebf6aee8aa96d776f6012b64fe8a45e6f8816f1da820c90d5`。本地 EXE 的 SHA-256 为 `350e2ae539be5be4c07b0d4d6aa7f4404629e412d89cf7f95e70a1104e498040`，内部 player.zip 为 `7ecf359bc28d668526248c40397e28f5f86c145d021b5cadb3b53ae671567904`，Creator 为 `9db40a77e75601e8d32e33ba51b83fab6466de99aa5b644f3d96b3587bb26246`。

## Creator 的 be.789 只读观察插件

- Developer 模式下可以通过 `riz dev --bepinex on` 显式加载三个随包示例。复用现有宿主和事件总线，配置、场景与单局、依赖汇总由同一 be.789 Chainloader 处理。默认关闭，标准玩家模式不会加载，未引入第二个 Doorstop。
- 从普通版及 LOCAL 版成品分别执行 21 项安装和宿主检查。两版还在 Player 随附的 .NET 6.0.7 下独立复测，均完成 20 轮模拟开局和结束，SDK 模组共收到 41 个通知，重复启动被拒绝。安装器自测分别通过 71 和 79 项。解决方案 Release 构建 0 错误，LOCAL 冻结流程通过 1144 项音频与内容检查。
- 以上验证使用隔离文件和模拟游戏事件。尚未验证在真实游戏同局运行、生成游戏类型绑定或加载一般第三方插件。Creator 提供三个示例的源码和引用，be.789 依赖由作者从本地提供。
- Player 9 项模组、226 个安装文件，指纹为 `71492c1993b926d266c796015abddb5b06f774a2e0c467dfc7438056b43d2ea4`。本地 EXE 的 SHA-256 为 `af408f53699bbccf24a87e89e93f91b8b3c65aeeef6c0350c7bbe7118507f75d`，内部 player.zip 为 `74c7aba2fb7a7932d1c317334fbb8fd93e2274bbca149deb942cffaf2d144001`，Creator 为 `928388a0ff8aba326af4a93d59729e82a8870c5aea40bb13e5abc62db584d291`。

## 从 Creator 开发面板重载托管模组

- 选曲页的开发面板可逐个确认停用、重载和启用。`riz dev <项目> --stage` 只备份并替换开发副本的磁盘文件。Player、开发面板及安装器导入的 ZIP 归属受保护。取消确认时保留内存中的原实例，磁盘文件仍然是新版本。
- 宿主 40/40、界面与输入 152/152、Creator 八种替换结果通过。确认后只加载事先校验的字节。检查涵盖弹窗期间磁盘再次改变、请求取消、请求方停用、场景过期、模组重启后实例变化。独立 Creator ZIP 的开发面板通过 20 轮启停与场景切换模拟。
- 普通及本地谱版安装器分别通过 72 和 80 项，五个模组的独立 Creator 产物与本地谱版逐文件相同。冻结源码的音频与内容检查通过 1144 项，本轮未启动游戏，F10 的原版布局和真实游戏进程中的重载仍待验收。
- Player 9 项模组、226 个安装文件，指纹为 `8793c685f4a96f46cb4cc7036d01f9d4d4be109b893813822b5c0585fb62f0a9`。本地 EXE 的 SHA-256 为 `9d97e9e5734b83ed502c6d5c44e2e54fae36fc1a1e38de746d52305bc4c65f8e`，内部 player.zip 为 `c5750e1a7ad975393ea1146c40876b0314b118da03a99b9a5e2c9bbc36e6da8a`，Creator 为 `d4a159f471a2bed35fc00a1e6095f07ce3f3a36e79a8334710ac9055fc27f001`。

## Player、Creator 与 SDK 共用能力目录

- 64 项能力由 SDK 同时提供给 API 文档、Creator 查询、F10 能力页和 Player 导入预检。49 个强类型入口逐项核对服务类型与 ID，14 个细分查询保留显式调用，1 个预留标识不提供服务。静态声明不等于游戏当前提供此能力。
- 发行 SDK 通过 16/16，解压 Creator 后编译两组用法并执行离线查询、错误参数和无代码项目检查。开发面板通过 20 轮启停与场景切换模拟，面板安装 59 项、导入与待办 73 项通过，覆盖开发模式、可选缺失、第三方提供者提示、拒绝未知必需项和预留项。
- 普通和本地游玩版本分别通过 72、80 项安装检查，独立 Creator 的五个模组逐文件匹配。本地版音频与内容 1144 项通过，两个独立的映像映射进程验证初始化顺序。本轮未执行游戏代码，F10 和原版弹窗仍需实机验证。
- Player 9 项模组、226 个安装文件，指纹为 `2cceecaf241372a9b34ca3d44a47d07bc975ac9d495b76db37e33e4c113b25ee`。本地 EXE 的 SHA-256 为 `8302adfa958653941817553dd55c736454f1f19dc550d283178b9607028af6bd`，内部 player.zip 为 `0544eba342cd9c0f536918810a0f2761cbf776bf8ba0b9578f5daa32233dd0a7`，Creator 为 `17c0a27f7b0192b018001279f0864849d1427029329b4a68e2418536c5d1aa9f`。

## Creator 无代码三难度曲目与音频转换

- 新建曲目可指定 easy、hard、insane 任意组合，单独选择 hard 时保留原版难度编号 1。原版音频格式和 Player 保持不变，作者源目录可使用 music.ogg、music.mp3、music.flac、music.wav，或原样使用合规的 song.wav。
- 从新生成的 Creator ZIP 解压运行命令。用自带曲目制备四种输入，逐一验证 44.1 kHz 双声道、单声道转换、音频时长、源文件未变、试听文件夹与 ZIP 内容相同。拒绝重复难度、多音频歧义、损坏的 OGG 和覆盖已有输出。指定音频可解决歧义。三难度成品只含一份 PCM16 音频、曲绘、清单、三张谱面。
- 本批只改变 Creator、测试和文档。用新生成的三难度 OGG 曲包和新 Creator 重新测试同指纹 Player，普通版 75 项、本地游玩版 83 项通过。重复导入的两份曲目均与 ZIP 逐文件相同，直接安装也验证了默认拒绝覆盖与显式保留。五个独立模组与 Player 文件一致，未启动游戏。
- Player 9 项模组、226 个安装文件，指纹为 `2cceecaf241372a9b34ca3d44a47d07bc975ac9d495b76db37e33e4c113b25ee`。本地 EXE 的 SHA-256 为 `8302adfa958653941817553dd55c736454f1f19dc550d283178b9607028af6bd`，内部 player.zip 为 `0544eba342cd9c0f536918810a0f2761cbf776bf8ba0b9578f5daa32233dd0a7`，Creator 为 `c9754b2ab3e8b53f8093b1682e6980de41ee8baaf07f3e17ef4f63659c78b60e`。

## SDK 列表设置与查分筛选

- 新增 `ctx.Settings.AddChoice`。每项用稳定 ID 保存，允许变更标签或排序。开关和列表共用同一注册表、32 项总限额、选曲页原版确认和取消逻辑。管理端改为 `ReadSettings`。查分支持全部难度、当前难度、未通关或无记录，仅在点击时读取一次原版曲卡。
- 新 Creator 的 SDK 有 64 项能力、83 个公共接口。发行 SDK 16/16、界面与输入 155/155。模拟 20 轮确认和持久化选择，外部改动、场景替换、同值、过期注册、伪造快照、停用与撤回均不覆盖原配置。独立 ZIP 的模组管理、查分、结算及开发面板分别通过模拟验收，包含 20 轮启停或切换。
- 普通版与本地游玩版安装器分别通过 75、83 项，安装面板 59 项、导入与待办 73 项，音频和内容 1144 项。五个独立 Creator 模组与 Player 文件一致。中断后沿用已验证的源码快照和六组件构建，重新执行映像初始化和包装步骤，未启动游戏。原版布局、输入及实际成绩显示仍待实机验收。
- Player 9 项模组、226 个安装文件，指纹为 `130c6b3c493890c4eef3f00ba4f47c7840cbe9e38ed10a0c1248e78a9409aa97`。本地 EXE 的 SHA-256 为 `ddc538621b4eb751278ea15d71c8b86e5ed692b5f66db44298f660045416e774`，内部 player.zip 为 `bb2a7dcf9832a827010eeb3eceb90aca509e3a60ccb78f828c946dd4e343c7aa`，Creator 为 `c19c0f38b0f55c2ca7b94141a0961855e934a3158cfa4926964383948e4f4b52`。

## 原版游玩控制的单次请求与执行回执

- SDK 新增 `ctx.Gameplay.Request`，复用现有控制权和命令阶段，每次只排队一个原版暂停、继续、重试、跳过或返回操作。执行前复核同一局次和本地保护。`Completion` 提供终态，`Receipt` 保留即时读回。原版回调返回不代表已经进入下一局。显式申请的控制权仍由申请者释放。
- PlayKeys 与 Practice 共用单次请求。从最终 Creator ZIP 独立编译并由测试宿主运行，分别通过 20 轮、80 和 42 次派发，覆盖焦点、连按、取消和局次变化。初次游玩控制测试缺少原生夹具，补齐后游玩控制 309/309，命令收发 32/32，SDK 分发 16/16。
- 初版 F10 在第 76 个显示宽度单位之后截断长限制。修正后完整显示绑定条件、跳转及变速限制、成绩影响和恢复说明。核对 64 条限制长度，七页开发面板独立运行 20 轮。UI 与输入 155/155，面板安装 59/59，导入与待办 73/73。
- 重新冻结源码并构建六组件。音频与内容 1144/1144，两个隔离进程通过映像初始化。常规和本地游玩版分别通过 75、83 项安装检查与独立 EXE 自检。两包中的七个模组均与 Creator 独立 ZIP 逐文件相同。本轮未启动游戏，真实键盘、练习触发、原版菜单与跨场景重试仍待实机验证。
- Player 9 项模组、226 个安装文件，指纹为 `d650e172762058f2f89972f4b817ac40b50e2303dabd8cc37d4c4d83968150ef`。本地 EXE 的 SHA-256 为 `9187d760a10cfbdb18cd417bd53a5cd4180193ed8d5fb5e1d9b2e74b851670ab`，内部 player.zip 为 `5b13928bbfa82ac20fc28f1aae7e7d6d321fd5142a336aa31b1d0c9974ef3f51`，Creator 为 `fccc4c8c0847ac7d57e0a93fbe84cf1a607c7a571095d54c2d0fc4b638085bb1`。

## Creator 离线监听与开发项目安装

- 从新生成的 Creator ZIP 创建 Fast/Late 项目并运行 `riz dev WatchDemo --offline`。实际启动文件监听与编译器，依次验证首次编译、语法错误、编辑器原子替换、相同内容保存和清单变化。确认修复后 DLL 指纹变化，相同内容不重复发布，清单改变时停止，没有创建环境变量指向的游戏目录。首次测试发现编译失败留下空目录，修正后本轮临时构建目录为空。
- 离线和连接游戏时共用构建及单 DLL 检查。模拟宿主回执的八种重载结果和一次隔离重复安装通过。以实际 CLI 分别在两份隔离 Player 目录创建和部署 SDK 模组。没有宿主时拒绝重载和暂存，重复安装保持原 DLL。常规版 78/78，本地游玩版 86/86。
- 运行时不变。核对 Player 文件、指纹和 SDK 引用，七个独立模组逐文件相同。重新验证多难度曲目、四种音频输入、声道转换和损坏音频拒绝。没有连接真实游戏，原版画面和同局重载尚未验证。
- Player 9 项模组、226 个安装文件，指纹为 `d650e172762058f2f89972f4b817ac40b50e2303dabd8cc37d4c4d83968150ef`。本地 EXE 的 SHA-256 为 `9187d760a10cfbdb18cd417bd53a5cd4180193ed8d5fb5e1d9b2e74b851670ab`，内部 player.zip 为 `5b13928bbfa82ac20fc28f1aae7e7d6d321fd5142a336aa31b1d0c9974ef3f51`，Creator 为 `25f7e15ecb94a6282c2a10d052192e2ad597e0e3890284c0ba3621e7c2504cb7`。

## 原版曲卡与独立本地成绩

- 使用 SDK 共享服务查询本地记录，按玩家选择定位曲卡，原版 PLAY 仍由玩家触发。同名曲目保留副本后缀。启动和结果采集仍按当前曲目修订和持有的局次回执校验。成绩键只负责查表。
- UI 与输入 157/157。独立 Creator 管理模组验证了 16 张谱的分页、查看成绩、弹窗持有焦点、返回、仅定位、服务重载和曲目移除。首次联测发现设置按钮被曲卡拦截，第二次发现弹窗期间定时刷新会关闭曲卡。修复后旧选择在弹窗中保持，官方导航仍受保护。损坏、重复、未知版本及计数冲突的存档均保留原文，跨模组传递的临时记录保留「仅本次运行」状态。
- 音频与内容 1145/1145，覆盖两种 WAV 读取方式、修订、曲绘、音频、谱面、计分参数与难度差异。六个托管组件编译完成，两个独立进程通过映射验证。SDK 分发 16/16，64 项能力与 84 个公共接口。用解压出的 Creator 及全新 NuGet 缓存编译说明中的查分示例，零警告、零错误。
- 普通与本地游玩版安装检查分别为 78/78、86/86。重新用锁定依赖建立 be.789 测试目录后，共存场景 26 项、插件目录 18 项通过。两种单文件均拒绝已改动的核心组件。七个独立模组的 DLL 和清单逐一匹配，另核对了曲库入口、共享 SDK 和可选能力。
- Creator 运行监视、编译恢复与安装检查通过。PlayKeys、练习工具和开发面板分别完成 20 轮离线验证。未启动游戏。原版弹窗实际布局、手柄输入、游玩和跨进程成绩保留仍待实机核验。
- Player 9 项模组、226 个安装文件，指纹为 `1edb309f66ee81de01b7e710c48b72ed5949869fbba5d5b7aa63e77ef27909d3`。本地 EXE 的 SHA-256 为 `87fab7242eea54f5ffa9a00597b7b3dbf5e49e5489f7bda4cc313fcdb9de5981`，内部 player.zip 为 `a6ffa74e93127d781c1a491437f9da198d2fa2c2f7d92c545822b27936c46c0a`，Creator 为 `27980a56c9d2a8994d2be964bb8be65ce7e80fc4403946931b80aa5870529a95`。

## 按需观察原版控制回调与 Creator 单一清单

- 判定、暂停、继续、重试、暂停菜单返回和跳过由同一个只读服务声明。首次有效订阅才解析该方法，最后一位观察者离开后撤销逻辑监听。测试验证了共用生命周期入口、失败时保留其他方法、原版抛错不发 After、外部接收者过滤和重试入口连续释放 20 轮。原生安装和游戏方法由受控实现代替。
- 原版回调 222/222、游戏适配 99/99、模块 64/64、界面与输入 157/157、基础插件 21/21、宿主 25/25、SDK 分发 16/16、音频与本地内容 1145/1145。两个隔离进程验证 CLR 早期接入，未执行游戏代码。
- Creator 的 13 个独立 ZIP 由正式加载器读取，均使用 RizMod 和清单身份。随包 SDK 的 64 条目录包含 50 个强类型入口、13 个细分查询和 1 项预留。离线编译通过成绩查询和重试回调教程。运行监视和错误恢复、安装与重复 ID 保护、游戏内管理、F10、查分、判定分析、练习和快捷键均在隔离环境验证。
- 普通版安装 78/78、本地游玩版安装 86/86。两版和 Creator 中共同打包的 7 个模组 DLL 及清单逐项比对一致。新版本的回调顺序、UI 输入和帧耗时尚未实机验收。
- Player 9 项模组、226 个安装文件，指纹为 `a4835ea81a3e3ba6bd15b582048a4c5b4134825809dbcb05f6f015a833374c03`。本地 EXE 的 SHA-256 为 `814106cbea4fc7a0648b5d05fd627cf4ba693c152eac4b71d896b5eed4305df0`，内部 player.zip 为 `e6249d6a63aa5d18655ef7fda46b57ed16f24bf9fb66660b452df72dc8b94bf8`，Creator 为 `69ee70aab8a1e7dad5b216d66672606ef9352e72b1e71fb3841c2173cea0ab22`。

## Creator 离线调试 be.789 与 SDK 模组

- `riz new Signal --template be789 --id studio.signal` 创建单一清单工程。`check/build/pack` 校验 be.789 引用和声明。`dev Signal --offline --from <BepInEx> [--with <SDK 工程>]` 在独立进程内复用实际插件加载和配置机制。仅运行可信代码，进程隔离不提供安全沙箱。
- 直接解包 Creator 验证 42 项。新作者的 BasePlugin、三份随包 BasePlugin 和独立 SDK 模组共享两次模拟开局与结算，检查 400000、800000 两次成绩归属、配置保留、失败退出和错误声明拒绝。13/13 SDK 示例可独立加载。复测快捷键、练习、查分、结算扩展、重载和安装。
- 本地谱运行时 1145 项检查、两个隔离进程通过。普通与本地谱单文件安装器分别通过 78、86 项检查，两种运行时的 7 份共用模组 DLL 和清单均与 Creator 对齐。作者观察器 ZIP 只用于离线测试，不可直接装入 Player。未执行游戏或 Unity，不认证任意 BepInEx 插件、原生依赖或类型绑定。
- Player 9 项模组、226 个安装文件，指纹为 `1194591c1538acac9a72a217b8483ad61ee42f74bfdc319fd984b0529afcdbac`。本地 EXE 的 SHA-256 为 `f4ba418dbd2a47639e65be269cf0c1432b3e1d4329c32324a85ff376d9c17f04`，内部 player.zip 为 `3eb9122ef7f285097ace528eb7afae1e35e7bfc67bfb3414135fc1b2b4211a24`，Creator 为 `e72740c7e60a34fd2c94ad159f7a73e221be82c75562105bd4ac6ea1cf48a4c6`。
- 首次 GitHub 构建在 Creator 步骤报 NU1101。作者工程改用随包 NuGet 配置并核对 SDK 包，缺少的 .NET 6 引用包可按需还原。关闭本机备用包目录、使用空缓存重新验证，44 项通过。上面的 Creator 指纹保留作初版记录。

## 从主菜单和选曲页管理模组

- [#216](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/216) 的 [PR 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/50616072452) 和 [合并后构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/50617276082) 各完成 39/39 步并生成 10 件产物。桌面两包从合并版 `f21b1c41a2e0eb44f33a9b8b8d2e696610bb5c3a` 构建。
- 使用同版本原版场景文件检查 `SettingCanvas`、标签、确认窗口和返回流程。主菜单和选曲页的模组按钮均使用原版标签。UI、游戏、模块、基础插件四组分别通过 159、99、64、21 项。新建场景时销毁旧入口和未完成的弹窗，主菜单可查看本地记录，仅选曲页提供谱面定位。用新包的管理模组和本地浏览器重放两个主菜单与选曲页之间的切换，同一难度成绩保持 813 分，全程只发生一次开局。
- Creator 13 个独立示例、be.789 离线作者工程 44 项、查分、结算、20 轮启停和快捷键通过。LOCAL 构建通过 1,145 项音频与内容检查、六组件编译和两个独立 CLR 进程的预初始化验证。浏览版与 LOCAL 的隔离安装各通过 78 和 86 项，两版各对照 Creator 核对七个模组的清单与 DLL。未启动游戏，原版画面布局、输入、过场与帧耗时仍需实机验证。
- Player 9 项模组、226 个安装文件，指纹为 `2b37f77625a838cc79763ce11d1bfa8a796c65d291533b51cbf252bcfdf331b3`。本地 EXE 的 SHA-256 为 `85369135b0ec60f789582e8ee221e44914b25586c25dc4a0d66ea8d4bdda2e18`，内部 player.zip 为 `d4d206d51b98a1c3e8cd5e9e1f67b5a9d2018a1dee0ba3ef552bf49d39765302`，Creator 为 `31b44291ab2427ba83c2a54b427dfc34473e264577539062267ef227ee21bb29`。


## Creator 原生依赖与 Player 拒绝提示（PR #217）

- `riz new --template be789-native` 会生成 `RizScore.cpp`、`Build-Native.ps1` 和带 `nativeDependencies` 的单一 `plugin.json`。Creator 仅接受项目目录内 `native/win-x64` 的 Windows x64 PE32+ DLL，逐项核对 SHA-256、导出表、无 CLR 元数据、大小和文件名，不加载 DLL 来完成 `check`。
- `build` 和 `pack` 只复制清单中声明的库。`dev --offline` 每次都要求 `--allow-native`，在新的 ObserverHost 进程中再次校验作者 DLL、插件摘要和清单摘要，只向作者程序集安装 `DllImportResolver`，不改变进程级 DLL 搜索路径。正常 Player 不导入 `*-be789.zip`，会提示作者使用 Creator 的 `riz dev`。
- 真实 x64 C++ 示例和 SDK companion 共同运行两局模拟结算，分别输出差值 350000 和 0。修改配置后重启输出 510000 和 110000。Creator 检查为 77 项，包含错误摘要、路径、系统 DLL 名、托管 DLL、未授权选项、归档内容和临时库清理。安装器拒绝两个开发归档，UI/input 159 项、浏览版 78 项、本地游玩版 86 项通过。
- 这些是 Windows x64 离线作者检查，不等于 Rizline 实机原生插件准入。Player 仍不加载第三方 BepInEx、原生库或 Unity 类型绑定。

## 游玩 HUD 和暂停菜单

- 对 Steam 27110683 的同版游戏副本执行 `python -B scripts/diagnostics/check_stock_local_ui.py <游戏目录>`，结果为 `PASS`。在 `sharedassets4.assets` 中核对普通局控制器的两个同名 Canvas。左右计分文字都指向 431 的子树，暂停控制器独立指向 247 下的曲名、曲师和导航组。两个曲师标签均只有 RectTransform、CanvasRenderer、Text。
- `RizToolbox.UiInput.Tests` 165/165、`RizToolbox.Game.Tests` 100/100、`RizToolbox.BasicPlugins.Tests` 21/21。覆盖同局多模组、暂停和继续、重试、切换场景、来源失效、异常回调、标签过期、窄屏边界、独立停用和最终成绩归属。原版计分文字按原样显示，缺失时不换算准确率。
- 独立包验收使用 `Test-AuthorKit.ps1` 编译的 `hud-package`，运行 `dotnet run --project tests/RizToolbox.UiInput.Tests -c Release -- --creator-hud-package <hud-package>`。20 轮启用、游玩、暂停、隐藏、重试和停用应产生 60 次挂载、60 次释放、40 次时钟读取以及零个独立窗口。
- 静态资源与受控宿主只能核对布局依据和调用边界。实机需继续确认标签位置、文字对比度、暂停动画、键鼠及手柄行为。

### PR #219 包验证

同一源码树 `d505d03b47964afb5e2faf171f202de6ebcc237a` 的 [主分支构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/50635078595) 39 步通过，10 份产物。上节独立 LiveInfo 测试实际通过，20 轮内分别记录 60 次挂载、60 次释放、40 次时钟读取和零个独立窗口。普通 Player（224 个文件）78 项和本地谱 Player（226 个文件）86 项安装检查通过。两种包均有 9 个模组，7 个共用模组的 DLL 与清单和 Creator 逐一相同。离线单文件交付的 SHA-256 如下。

| 文件 | SHA-256 |
| --- | --- |
| 本地谱 Player | `42af6fb559b9710862cbcf3606b7685a0b3750866baa5a1c83d0ecd30490b952` |
| Creator | `34a6332b5b95552d0c5d350dcace348d76be92542633e8b3135f1c3bb36b016a` |

## F10 原版层级

- Steam 27110683 离线资源校验新增 `level7` 和原版画布子项顺序。`check_stock_local_ui.py` 已核对主菜单、选曲页和结算页的六个根节点，以及普通局控制器两个同名画布的顺序。保留场景 FakeMainMenu 的实际对象引用仍待实机复核。
- UI 和输入 168/168。覆盖普通会话拒绝、主线程限制、作用域撤回、跨模组和复制记录拒绝、重入、切换场景、同名节点替换、读取中途出错、页尾、深度上限和释放。
- 用单独打出的 SDK NuGet 引用编译 DeveloperPanel，将 DLL 和清单交给 `--creator-developer-package`。20 轮检查通过，活动面板收起后每轮恢复到 1 个作用域、12 个资源、6 个缓存服务。浏览同一页时宿主不再重复打开层级。
- 仅核对静态资源和受控宿主。原版节点的运行时获取、视图布局与输入效果仍需 Steam 实测。

## be.789 类型绑定状态

在隔离目录中使用 be.789 自带的 Cpp2IL 读取 Steam 27110683 的原始游戏文件，工具在初始化时拒绝当前元数据格式。没有生成游戏类型绑定，也没有向玩家环境加载第三方原生代码。此失败与原版界面层级的只读查询无关。

### PR #220 包验证

[PR #220](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/220) 与 [main](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/50640863481) 的 39 个步骤均通过。下表为同一源码树 `5fdc04d2884bb9c500bf331540e394f1f61b2410` 在本地构建的预览包。

| 文件 | SHA-256 |
| --- | --- |
| 本地谱 Player | `54a1726f6c1343a256fdd368de6e7544437a194e8f088868e3aaeca7c19faf67` |
| Creator | `6e96aab46c4b9911c01beb43a692b53ce9aec4eef2f5a2c8c6254fa2b7efad0c` |

- 常规包 78 项、本地谱包 86 项安装检查通过。7 个共有模组的 DLL 和清单一致。本地构建通过 1,145 项音频与内容检查、六组件构建和两次独立 CLR 初始化测试。
- 首次使用上次构建的 Hosting 测试宿主只能加载 12/13 个示例，缺少 `DeveloperUiNode`。重编宿主后核对 SDK 指纹一致，再加载同一批 ZIP，13/13 通过。面板、结算、曲卡查分、HUD、练习和启停的专项检查通过。

## Creator 结算文字预览

- `riz dev TimingDemo --offline --preview --once` 从模板构建独立的 SDK 模组。子进程校验清单及 DLL 后使用正式的 PluginHost、事件分发、作用域、结果注册和文本限制。只读模拟场景和两次结算，不加载游戏。第一局提供 Fast 3、Late 1，第二局不给偏差统计。
- 37 个字符能出现在普通结果，无法放入本地弹窗。回调抛错后仍可观察第二次结果，单次模式返回非零。文件监听模式经过编译失败、回调失败、原子替换修复、重复保存和清单变更停止。错误的 DLL 或清单指纹均在加载前拒绝。
- 对应 UI 和输入 168/168，Hosting 25/25，Creator 替换与回滚 8 个场景通过。离线预览不验证原生界面、手柄、真实判定或 Steam 会话中的热重载。

### PR #221 包验证

- [PR #221](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/221) 在 [Windows 构建](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/runs/50645151243) 完成 39 个步骤。首次 CI 在验证错误指纹时由 PowerShell 提前抛错，已在相同严格模式下复现并修正。修正只改验收脚本，以下交付文件的输入未变。
- Creator 单独构建的 13 个模组均加载成功，CLI、独立进程与两套测试宿主使用同一 SDK。be.789 共 77 项检查通过，含托管与 C++ 作者示例和独立 SDK 模组的两次模拟游玩。Player 常规版 78 项、本地谱版 86 项安装检查通过，本地谱版另通过 1,145 项音频与内容检查和两次隔离 CLR 初始化验证。

| 文件 | SHA-256 |
| --- | --- |
| 本地谱 Player | `836b7d85970982e78853c29b39b17f68cb99c562868b84a65c73ab9cd75d1941` |
| Creator | `c429edd65e6d683709191e107e72b322b9554a77a3760c3e1d529dbf5208274f` |

## F10 模组依赖与冲突

- 宿主 41/41、核心 28/28、UI 和输入 168/168。主线程按需读取冻结清单，校验必需和可选关系、未安装目标、加载顺序、反向冲突、版本上下界、停用前后快照。停用服务方后，直接和间接使用方的回调顺序与预测一致。只读查询不触发游戏状态采集。
- 使用独立 NuGet 引用编译开发面板，检查目标撤回、从模组页进入和返回、分页、手动刷新、切场景和关闭。20 轮保持 1 个作用域、12 个持有资源和 6 个缓存服务。未实测 Steam 画面和实际输入设备。

## F10 修改审计页

- Creator 独立面板加入第九页“效果”。它调用现有 `riz.gameplay.modifications` 只读服务，显示当前局次、未关联计数、最近记录和仍在生效的修改。没有服务时显示明确不可用状态，不创建替代窗口。
- UI 和输入 168/168。独立 SDK 面板用模拟审计服务验证 32 条记录首尾翻页、5 个生效修改、5 类丢弃计数、未知暂停状态、读失败后重试、刷新与跨场景缓存失效。20 轮打开、切场景和关闭后，均保持 1 个作用域、12 个持有资源和 7 个缓存服务。
- 这批没有启动 Steam，也没有宣称真实 HUD、手柄或原生画面已验证。审计数据沿用框架已经验证的局次关联和修改来源。
