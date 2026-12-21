# Creator 开发面板联动

2026-12-21，Steam 27110683，RizToolbox 0.4.0，SDK 1.8.0。使用独立游戏副本和隐藏测试桌面。Creator ZIP、面板 DLL 与 Player 安装指纹见 [result.json](result.json)。

- 从解压的 Creator 项目单独编译面板，检查安装到副本的 DLL 与打包结果相同。
- 离线运行 `RizToolbox.UiInput.Tests --creator-developer-package <模组目录>`。覆盖版本化服务、无效请求、模态确认保护、原版回调订阅回收、停用后服务撤回及 20 轮开关和场景切换。
- 在游戏关闭时对副本运行 `riz dev --panel on`。使用 `scripts/diagnostics/Test-ManagedReload.ps1` 并指定 `-UseCreator -DeveloperPages -IsolatedGameDirectory <副本> -KitDirectory <Creator> -Out <新目录>`。脚本用公开 SDK 编译另一个模组，进入原版选曲页后逐页调用 `show`，再等待 `status` 确认控件更新。
- 面板停用并重新启用后，调用方用 `riz dev --once` 重载。同一场景两轮各完成九页，服务代次从 1 变为 2。每轮观测到一个 F10 注册，停用后作用域、持有资源和服务缓存均归零。两次调用方激活对应两个不同的设置实例。
- 首次检查遗漏了日志中的模组名前缀，导致比对失败。保留完整前缀后在新会话中严格核对 18 条记录及顺序。游戏正常退出，执行 `riz dev --panel off` 后运行配置和启停清单与开启前逐字节一致。

`ready` 表示面板成功更新了游戏内控件。物理按键输入、不同分辨率的可读性和实际像素布局需另行验证。
