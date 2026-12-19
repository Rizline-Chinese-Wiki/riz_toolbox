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
