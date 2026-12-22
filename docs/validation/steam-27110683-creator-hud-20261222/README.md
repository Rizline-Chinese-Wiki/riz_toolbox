# Creator 的游玩、暂停与结算文字预览

本次只更新 Creator。使用 [Player 0.4.0 的同一份运行时](../steam-27110683-text-attachments-20261222/)，目标为 Steam 27110683、SDK 1.8.0。作者可在解压目录里运行[游玩示例](../../../templates/author-kit/README.md#在游玩和暂停时显示连击)或[判定分析示例](../../../templates/author-kit/README.md#预览两次结算)。请只预览可信项目，独立进程具有当前用户的权限。

## 用解压包验证两局

1. 用 `riz new HudDemo --template hud --id studio.live` 创建模组。运行 `riz dev HudDemo --offline --preview --once`，确认每局都按游玩、暂停、继续的顺序打印文字。暂停保留原计数，继续后连击从 6 变为 9。第二局右侧计分栏为空且出现 Challenge。时钟服务缺失时使用原始谱面时间。
2. 增加两段文字和一段返回空值的文字。四行可用空间下，原有三行显示两行，另两段各占一行，空段标记为 `Hidden`。单独传入带富文本标记的内容时，预览报告 `FormatFailed` 和 `InvalidArgument`，正常的暂停文字仍可见，命令返回非零退出码。
3. 再创建 `timing` 项目。验证普通结算可放下的长行在本地弹窗标为 `OutOfSpace`，下一局正常显示。保存、编译失败恢复、回调失败恢复和同内容去重均通过。

命令使用真实托管插件加载、生命周期和排版逻辑，游戏状态由两局合成数据提供。预览不启动 Unity，不能验证实体输入、画面遮挡或字体。检查代码见 [Test-CreatorCommands](../../../scripts/diagnostics/Test-CreatorCommands.ps1) 和 [Test-CreatorHud](../../../scripts/diagnostics/Test-CreatorHud.ps1)。

## 从作者包到玩家包

- 13 个独立示例从解压后的 Creator 编译，7 个错误配对被拒绝。Player 中与示例共用的 7 个模组逐文件核对一致。UI 与输入检查通过 173 项，打包的 LiveInfo 在受控界面执行 20 轮启停和场景切换。
- 用两份新项目生成 `studio.live` 和 `studio.timing` 的 ZIP。单独的测试目录只复制本版三个原始宿主文件用于版本核对。调用安装器的公开接口安装常规版，预检、导入两份 ZIP，再升级为本地游玩版。
- 两个版本均拒绝同 ID 重复导入。升级后核对两份清单、两个 DLL 和启用状态，安装器未发现待修复文件。此处未启动游戏，也未从图形界面手动导入。完整记录见 [results.json](results.json)。
