# RizToolbox SDK 1.8.0

用于框架 0.4.0 的编译期引用。开发目标为 Windows x64 上的 Steam 27110683。请先查询运行时能力，再使用具体操作。

## 引用

```xml
<PackageReference Include="RizToolbox.Sdk" Version="1.8.0"
                  IncludeAssets="compile" PrivateAssets="all" />
```

项目以 `net6.0` 为目标，入口类实现 `IRizPlugin` 并提供公共无参构造函数。把插件 DLL、私有依赖和 `plugin.json` 放在游戏目录的 `BepInEx/RizToolbox/mods/<插件 ID>/`。运行时由宿主加载 SDK，插件目录中不要放宿主或 SDK 的 DLL。

## 生命周期与能力

- 在 `Enable(IPluginContext)` 中获取服务和订阅事件。在 Unity 主线程调用游戏服务。后台工作只处理已复制的数据。
- 订阅和资源交给插件作用域管理。停用或提供者撤回后，重新查询服务。旧句柄不会随新一轮启用恢复。
- SDK 1.x 统一使用程序集标识 `RizToolbox.Sdk, Version=1.0.0.0`。清单中填写 `minSdk` 为 `1.8.0` 和不包含在范围内的上限 `maxSdkExclusive` 为 `2.0.0`。
- 查询失败时根据 `Error.Code` 或 `KnownCode` 处理，保留 `CapabilityId`、`TargetId` 和 `Retryable`。向用户显示 `Message`。
- 在原版选曲页，可调用 `SelectOfficialEasy` 请求选中当前曲包中的 EASY 谱面。读回卡片、取得玩家确认后再调用 `PlaySelectedOfficialEasy`。开局以实际的 `RunStarted` 事件为准。
- 本地谱开局前调用 `ILocalCatalogSelectionService.CheckPlaySupport()`。普通预览包可浏览，缺少引擎支持时不提供本地开局。

作者工具包提供创建命令、模板、完整示例和开发时的状态查询脚本。
