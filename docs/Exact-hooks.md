# 精确方法观察 Hook

模组可通过 `ctx.Hooks` 订阅判定、暂停、继续、重试、暂停菜单返回和跳过。`Before` 表示即将调用原版方法，`After` 表示方法已正常返回。确认局次是否切换、退出或结算时，请另外观察 `ctx.Lifecycle`。例如，点击重试后原版可能拒绝请求，仅凭 `Retry.After` 不能清空本局统计。

当前发行目标为 Windows x64、Steam 27110683、Unity `2022.3.62f2`。`ControllerEventProfile` 用已登记的镜像指纹、方法签名和 RVA 验证每个入口。旧版 25977441 的映射只适用于该配置已验证的同址方法。

## 在模组中观察重试

在 `plugin.json` 的 `requiredCapabilities` 中加入 `riz.hooks.observe`，在 `RizMod.OnEnable` 中订阅。完整的 [HookMonitor](../templates/author-kit/samples/HookMonitor/Plugin.cs) 同时演示了判定回调与单局统计。

```csharp
var observation = ctx.Hooks.Subscribe(GameHookPoints.Retry, HookPhase.After, call =>
    ctx.Log.Log(LogLevel.Info, $"原版重试方法已返回，调用编号 {call.Invocation}"));
if (!observation.Success)
    ctx.Log.Log(LogLevel.Warning, observation.Error!.Message);
```

查询 `GetTargets()` 只读声明。第一次有效订阅才解析该方法并连接共享入口。某个点失败时读 `AttachError`，其余点仍可订阅。再次订阅成功会清除该错误。需要提前结束观察时释放返回的句柄，停用模组时宿主会自动清理。最后一个订阅者退出后，`NativeInstalled` 变为 `false`，共用这个方法的生命周期观察仍可继续。

## 宿主接入

以下位于 `RizlineAdapter` 的模块组合处，使用其现有 api/main/log/profile 对象：

```csharp
using RizToolbox.Adapter.Modules;
using RizToolbox.Core.Hooks;

var hooks = new HookDispatcher(main, log);
// 宿主将 hooks.ProviderFaulted 连接到 PluginHost.ReportPluginFault(id, error)。
modules.Add(new ExactGameplayHookModule(api, main, log, profile, hooks,
    Path.Combine(gameRoot, "BepInEx", "core", "dobby.dll")));
```

`ExactGameplayHookModule` 实现现有 `IAdapterModule`，负责符号校验、安装及 `RegisterScoped<IHookService>`；能力 ID 为 `HookCapabilityIds.Observe` (`riz.hooks.observe`)。ModuleManager 先撤回能力并结束插件作用域，再移除逻辑绑定。HookDispatcher 由宿主结束时释放。

原生补丁、replacement delegate、trampoline 和 Dobby 库都按进程保留。停用插件和释放模块只移除逻辑订阅；不能在仍有其他 native 线程可能进入时卸载代码或释放跳板。重新激活同地址复用同一补丁。

## 支持的实际目标

| SDK 点 | 游戏方法 | 当前构建 RVA | ABI |
|---|---|---|---|
| `GameHookPoints.Judge` | `NormalModeInLevelController.GetJudge(InLevelController.JudgeType, System.Single)` | `0x3C0310` | `void(instance, int enum32, float32, MethodInfo*)` |
| `GameHookPoints.Pause` | `NormalModeInLevelController.Pause()` | `0x3A2410` | `void(instance, MethodInfo*)` |
| `GameHookPoints.Resume` | `NormalModeInLevelController.Resume()` | `0x3A2440` | `void(instance, MethodInfo*)` |
| `GameHookPoints.Retry` | `NormalModeInLevelController.Retry()` | `0x3C1310` | `void(instance, MethodInfo*)` |
| `GameHookPoints.Back` | `PauseUIControl.Back()` | `0x3C3A50` | `void(instance, MethodInfo*)` |
| `GameHookPoints.Skip` | `NormalModeInLevelController.Skip()` | `0x3C17D0` | `void(instance, MethodInfo*)` |

Pause/Resume 与其他控制器可能共享机器码入口；receiver 在主线程经 `il2cpp_class_is_assignable_from` 确认属于 NormalMode 后才分发逻辑观察。其他 receiver 仍调用其原函数，不向 NormalMode 插件报告。

只接受非泛型、非 static、void 返回的指定签名。枚举必须是有符号 Int32 的四字节存储，第二个参数必须为四字节 Single，ref/out 或不同返回值拒绝。

## 地址与 MethodInfo 校验

适配器先从 IL2CPP 导出元数据 API 解析唯一方法、参数类型、返回类型和 static 标记，再读取明确声明的 Unity2022 MethodInfo 布局。该布局来源是 [BepInEx/Il2CppInterop 官方 MethodInfo_29_1 实现](https://github.com/BepInEx/Il2CppInterop/blob/master/Il2CppInterop.Runtime/Runtime/VersionSpecific/MethodInfo/MethodInfo_29_1.cs)，其适用起点为 Unity2022.1；2023.2 的另一个处理器不纳入本配置。

读取前调用 VirtualQuery，要求已提交、可访问且未跨区域。读取后将 name、class、return_type、flags、parameter_count 与导出 API 逐项比较；methodPointer 必须严格等于当前 GameAssembly 模块基址加上述已验证 RVA。入口还须为该模块的可执行 MEM_IMAGE 页面。任一不符都返回 `UnsupportedSignature`，不会尝试相邻偏移。

## 调用编号和判定数据

同一方法的一次 `Before` 和 `After` 共享 `Invocation`。不同方法可能恰好使用相同的编号，配对时需要同时使用 `point.Id` 和 `Invocation`。不要把编号当成局次 ID。

`JudgeHookObservation` 中的 `JudgeType` 和 `DeltaTime` 分别保留原版枚举整数和原始浮点参数。统计 Fast/Late 时使用原版结算中的计数，不从未确定单位的参数推算。其余五个方法只发布带编号的 `ControllerHookObservation`。

同一阶段按优先级降序、同优先级登记顺序分发。插件异常归属该插件并移除其订阅，其他插件仍可执行。宿主通过 `ProviderFaulted` 接入原有拓扑停用。不同版本、payload 或阶段被拒绝，`RequestMutation` 始终返回 `MutationNotSupported`；首版不允许更改参数、替换返回值或跳过原调用。

## 原调用、线程与重入

每个 native entry 都直接调用保存的 trampoline 恰好一次；原调用位于所有托管 catch 之外，观察者异常不能跳过、吞掉或重复它。finally 只负责清理重入状态；若原函数异常离开，不发布正常 After，也不重试原函数。

同线程同地址重入的原函数仍执行一次，嵌套逻辑 before/after 被抑制，避免插件递归观察；不同地址不继承这一抑制。off-main 原生调用同样执行原函数一次，但不会进行 receiver 类型读取、Unity 字段访问、root 创建或插件回调，只增加安全丢弃计数。

`GetDiagnostics()` 返回 NativeCalls、OriginalCalls、BeforeDeliveries、AfterDeliveries、SuppressedReentries、SuppressedWrongThread、Subscribers。NativeCalls 与 OriginalCalls 是入口/原调用尝试计数；BeforeDeliveries/AfterDeliveries 是该逻辑点经过 dispatcher 的次数，不是所有订阅者回调次数之和。NativeInstalled 表示当前模块逻辑绑定可用，不代表已经观察过正常游玩调用。

## 可复现检查与未验收范围

```powershell
dotnet run --project tests/RizToolbox.Hooks.Tests -c Release
dotnet run --project tests/RizToolbox.Game.Tests -c Release
dotnet run --project tests/RizToolbox.BasicPlugins.Tests -c Release
```

这些检查使用生产分发器、插件宿主、控制器声明和共享回调逻辑，替换了游戏方法、地址解析和原生安装。覆盖多个订阅者、生命周期共用重试、原调用异常、错误接收者、单点失败后恢复、撤回和重新启用。原版游戏中这六个入口的实际触发顺序仍需用当前 Player 核对。
