# 同批次 Player、Creator 与本地谱实测

2026-12-21，Windows x64，Steam 27110683，框架 0.4.0，SDK 1.8.0。基线为 `72357c8e`。测试使用独立游戏副本和隔离桌面。未改动 Steam 游戏目录或账号。

## 交付核对

Creator 保留 15 项常规运行时文件、SDK 包与引用程序集、7 项工具文件和 57 项示例输入的摘要。独立解压作者包后编译 13 个示例，按 ZIP 逐份记录摘要。替换 Loader、配置、观察宿主里的 SDK、曲库组件、示例源文件、引用摘要或示例 ZIP 时，打包器均拒绝混用。最后一项检查确认没有写出不完整的 Player。

| 构建 | 安装场景 | be.789 安装与宿主 | 安装器自检 |
| --- | --- | --- | --- |
| 常规 Player | 82 通过 | 22 通过 | 224 个文件，9 个模组，两种窗口尺寸 |
| LOCAL Player | 90 通过 | 25 通过 | 226 个文件，9 个模组，两种窗口尺寸 |

两组场景存在重叠。LOCAL 复用了已通过校验的原生组件，按当前源码重新生成托管候选包，另核对 16 个文件和 31 项证据。常规包与 LOCAL 的引擎、Loader 可以不同。Creator 针对 LOCAL 核对共用的 SDK 和游戏配置，其他文件逐项比对安装收据。完整的 EXE、ZIP、运行时指纹和回调摘要见 [result.json](result.json)。

## 修复与实测

上一轮为定位插件扫描问题临时更换了 Loader，并手动对齐了测试收据中的 MVID。此次 `riz doctor --game` 识别出磁盘文件与原收据不符。先停用开发环境，再用本轮 LOCAL ZIP 调用安装器修复，核对被替换的 Loader 已备份，随后用 Creator 重新开启开发面板和三个 be.789 观察插件。新收据由工具生成，未手改 DLL 或 MVID。复查 206 项运行时文件通过。

| 场景 | 结果 |
| --- | --- |
| [SDK 示例](sdk-fixture.json) | 2 次开局，2 次结算，结算重试后返回选曲。观察插件收到 6 次场景变化。 |
| [Creator 单曲 ZIP](imported-song.json) | `riz pack` 生成 Tide Signal，经安装器导入后比对四个源文件。到选曲页再启用曲库和浏览器。结算重试 → 暂停 → 继续 → 暂停 → 重试 → 结算 → 回到选曲。观察插件收到 8 次场景变化、3 次开局和 2 次结算。第 2 局中断，没有结算回调。 |

两次均使用已安装的 `local-play.json`，未传 `--riztoolbox-local-play`。仍启用 Developer、测试插件和日志参数。原版结果调用均为零，471 条原版成绩的摘要前后一致。进程正常退出，启用配置已按原字节恢复。首次导入测试在选曲后中断，恢复测试目录和配置后从头重跑，只记录正常结束的两次流程。

复核时，在安装 LOCAL 的隔离副本中使用 `scripts/diagnostics/Test-LocalCatalog.ps1`，指定 `-IsolatedGameDirectory`、`-KitDirectory` 和未占用的 `-Out`，加上 `-RunSong -IsolatedDesktop -UsePlayerLocalOptIn -ObserverScore Hidden -ResultAction RetryAndReturn`。第二组先导入 Creator 自带的 `samples/LocalLibrary/Charts/tide-signal` 曲包，再加 `-UseInstalledFolderDemo -TestFolderActivation -TestPauseRetry`。第二组的观察插件校验在同一批原始事件上离线执行，额外核对中断局的开始事件并拒绝虚假结算。

## 限制与待查

- 两组测试使用一音符短谱，无真人打击。命令探针未验证鼠标、手柄、玩家模式下的界面布局或正式发布环境。第三方原生插件和任意时间跳转也未在此验证。
- 导入曲包的结算重试用时 9.15 秒，暂停重试 9.61 秒。继续后 3.60 秒的 445 次采样中，最长间隔为 33.43 毫秒。采样间隔包含整帧，不能用作空框架开销。
- 两次 Unity 日志各有 167 条资源已释放告警和 1 条重复 Event System 告警。仍需区分原版场景行为与框架清理的影响。
