# RizToolbox 0.4.0 开发清单

当前只维护这份进度表。目标为 Windows x64、Steam 27110683、SDK 1.8.0。状态为开发预览。安装、实测和交付都按同一版本的文件验收。历史记录保留在 [validation](validation/)。

| 批次 | 本轮实现与验证 | 仍需完成 |
| --- | --- | --- |
| 1 运行成本、版本和生命周期 | 宿主保留场景和局次观察。其余模块由启用的插件声明唤醒。曲库按场景、设置、原对象身份和结果变化失效。9 个旧跳转实现移至历史测试。添加能力快照及差异命令。原版 Retry、Back、Skip、GetJudge、Pause、Resume 按当前已核对的入口接入。 | Back、Skip、判定和整局实测，空框架与 Basic 性能 |
| 2 曲库、成绩、判定 | 复用目录、成绩快照与判定服务 | 元数据、信息模组、判定实测 |
| 3 界面与设置 | 复用原版导航、输入、资源、设置和音频服务 | 示例和恢复验证 |
| 4 扩展与协作 | 复用共享 Hook、插件服务和修改协调器 | 新构建支持、插件共存和启停 |
| 5 本地内容 | 保留独立结算和保护前置条件 | 新版保护完成前禁止本地开局 |
| 6 作者交付 | 统一版本号，模板引用新 SDK | 作者包验证、CI、安装生命周期与性能验收 |

## 怎样判断某项能力能否使用

开发者模式下，在需要核对的游戏场景运行以下命令。保存历史时会按 GameAssembly 指纹区分游戏版本，并自动选择最近的另一版对比。同版本切换模组组合、场景或进度也会改变运行状态，请尽量在相同条件下比较。

```powershell
$r = ./scripts/Get-RizCapabilities.ps1 -GameDirectory $game -HistoryDirectory ./history
$r.snapshot.capabilities | Format-Table id, state, verification, reason
$r.changes | Format-Table
($r.snapshot.capabilities | Where-Object id -eq 'riz.catalog.read').operations
```

也可传 `-StatusPath <status.json>`，用 `-CompareTo` 指定旧状态文件或先前的 `-Json` 输出。报告只读取已写出的文件，不唤醒模块。`Dormant` 表示尚无需求，`Waiting` 表示条件未满足，`Unsupported` 表示该适配明确不可用。操作级别仍要检查 SDK 返回值。未声明场景的空数组不代表全场景支持。采样事件不能用来认定某个原版方法执行过。

## 构建与验收

- 本机用 `./scripts/Build.ps1 -SkipTests -PackageKind Runtime,Basic,Author -Steam27110683GameAssembly (Join-Path $game GameAssembly.dll)`。安装前确认玩家包清单的 `targetSteamBuildId`。不上传游戏文件。V5 旧引擎候选包有独立限制。
- 2026-12-13 第一批离线回归通过 SDK 10、Basic 17、模块 60、游戏 94、数据 30、设置 58、UI 与输入 113，共 382 项。另通过 `Test-RizCapabilities.ps1`。只在旧宿主快照上检查报告格式，不据此签署新版实测。
- 2026-12-13 在上述版本上复核控制器、暂停菜单和结算字段。入口地址与方法签名不变。继续逐方法核对加载模块、元数据和返回类型。启动时校验 Windows 只读文件句柄，在同一进程复用指纹，停用后不缓存可变文件。模块、Hook、游戏回归 62 + 216 + 94 通过，解决方案编译 0 错误。
- 隔离副本实测 `scripts/diagnostics/Test-OfficialRetry.ps1 -IsolatedGameDirectory $game -Out $freshDirectory` 通过。需 Developer 模式、Basic、official-play 和 official-control 两个测试插件。原版《Pastel Lines》EASY 暂停后 Retry，旧局只出现一次明确结束，新局为同谱不同 ID，计时走到 18.126 秒，进程正常退出。第一轮在异步日志刷出前读到了状态文件，脚本已改为有界等待。测试版 Adapter SHA-256 为 `0b65d04e702dddfde48feed6c52ef13a5543dbbbcd43f0a120c2fee324341df3`。Back 和 Skip 此轮仅确认注册。
- 发布前要实测正常、失败、暂停、重试、返回及连续换曲，检查 20 轮启停和场景切换，空框架主线程 P95 ≤ 1 ms、P99 ≤ 2 ms，Basic 稳态无归属于框架的 ≥ 50 ms 阻塞。另检查安装、升级、卸载、恢复、作者包独立编译和 GitHub Actions。
- 使用原版开局、暂停、继续和重试。变速须显式选择 `--riztoolbox-playback-rate` 并确认当局就绪。任意跳转搁置。未验证的写入操作保持关闭。
