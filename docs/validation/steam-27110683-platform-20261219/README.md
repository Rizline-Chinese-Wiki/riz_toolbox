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
