# UI、输入与菜单导航底层

## 本地谱与原版确认窗口

Steam 27110683 的使用路径为 **开始 → 选曲页顶部「本地谱」 → 选择曲目与难度 → PLAY**。普通浏览包隐藏 PLAY，开局能力由 `ILocalCatalogSelectionService.CheckPlaySupport()` 提供。原版界面、输入与成绩隔离的核对范围见[验证记录](validation/steam-27110683-local-stock-ui-20261219/)。

### 在选曲页挂一个曲包入口

先取得当前插件的 `IOwnedUiService`。在 `GetMounts()` 中查找可用的 `UiMountIds.SongSelect`。等场景为 `LevelList` 且原版曲卡就绪后再创建窗口。示例中的 `ui`、`showLocalSongs` 分别为服务和打开曲库的回调。

```csharp
var mount = ui.GetMounts().FirstOrDefault(x =>
    x.Id == UiMountIds.SongSelect && x.Available && x.Scene == "LevelList");
if (mount is null) return;
var created = ui.CreateWindow(new("my-catalog", mount.Id, "本地谱",
    new(new(0, 0, 1920, 1080))));
if (!created.Success || created.Value is null) return;
var page = created.Value;
var tab = page.AddDiscTab("open-local", "本地谱", showLocalSongs);
if (!tab.Success) page.Dispose();
```

保存成功返回的窗口和按钮句柄。此挂点只接受曲包按钮，按钮位置由游戏的曲包栏布局决定。场景或挂点代次变化时释放旧窗口，等新挂点就绪后重新创建。插件停用时一并释放。完整示例见 [LocalCatalogRuntimeProbe.SongSelect.cs](../examples/RizToolbox.Examples/LocalCatalogRuntimeProbe.SongSelect.cs)。

- 点开曲包后才调用 `page.ShowSongList(list, onCommand)`。同时只允许一个窗口接管列表。关闭时调用 `page.HideSongList()`，再把入口标题改回「本地谱」。
- `UiSongList` 最多包含 128 首曲目。每首 `UiSongRow` 绑定已登记的曲目快照、标题和收藏状态，含 1 至 16 个难度。选曲和难度均从 0 开始编号。空表的两个索引为 -1，`CanPlay` 为 false，`LastResult` 为空。超过三个难度时，三个原版难度槽随当前难度移动。
- `UiSongCommand` 的 Select、Chart 传回新索引。Play、Favorite、Return 由模组处理。更换曲目后重新提交列表。开局前检查选中版本和难度，调用已有的本地谱服务。仅将本曲、本版本、本难度的独立成绩传给 `LastResult`。
- 展示期间，读取或变更官方选曲、请求官方开局等操作会受限。退出页面、切场或停用后归还原有控件和快捷键。

### 复用游戏确认窗口

```csharp
var shown = ui.ShowChoice(new("replay", "游玩结束", "再来一次？"), answer =>
{
    if (answer == UiChoiceAnswer.Confirm) retry();
    else returnToList();
});
```

`retry` 和 `returnToList` 为模组提供的动作。标题最多 64 个字符，正文最多 1024 个字符，可用换行符分行。已有模态窗口时检查错误码，保留业务状态。打开成功后保存 `shown.Value`，用 `ReadPrompt()` 核对内容。原版确认或取消只触发一次回调。程序主动关闭时调用 `Dismiss()`，遇到窗口入场或另一个窗口置顶时检查失败结果，避免误关其他窗口。释放句柄不会代替玩家作答。

2026-10-21 源码更新：采集按键时和 Host 派发时都核对焦点、模态与文本编辑，关闭弹窗或失焦不重放先前被挡住的快捷键；每个回调前还复核动作代次，阻止回调内重绑接收别人的旧按键。见[回归与限制](validation/input-focus-capture-20261021/README.md)。这批变更尚无新包实机证据；以下 644 实体 F8 仍只属于当时的包。

B14 提供三个实验契约和实际原生 backend，旧 `IUiService` 不变。最新定向检查 **70/70**，包含新增手柄数字输入路径的11项回归，见[范围和证据](validation/gamepad-input-20261021/README.md)。[644包实体F8证据](validation/runtime-input-capture-fix-20261020/physical-key-proof.json)只验证当时真实输入更新后采集、Host帧排空、插件回调各一次。队列按invocation/updateCount去重，只复制已注册动作，采集和派发均核对焦点/上下文；溢出明确撤回采集。此前overlay、输入框、自有按钮和原菜单导航证据保留。原始Mouse.current被游戏禁用时报告SymbolVerified并跳过控件读取，自有UGUI按钮独立工作。新手柄硬件、双插件实际焦点/挂载、手动更新和完整场景矩阵仍缺，B14未完成。

## 创建自己的窗口和控件

current 手柄身份切换的源码补充：设备 A 直接切换 B 时也撤销 A 的旧 queued/drained epoch；按运行时 deviceId/InvalidDeviceId 精确验证，不依赖中间出现 null。73/73专项与实机限制见[设备身份回归](validation/gamepad-device-identity-20261021/README.md)。

插件只引用 [SDK 契约](../src/RizToolbox.Sdk/UiInputContracts.cs)。在已启用插件的 Unity 主线程取得服务；窗口、控件和输入动作随服务所在启用/子作用域释放，无须引用 Core、Adapter 或 Unity 程序集。

```csharp
var lookup = context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows);
if (!lookup.Available) return;
var created = lookup.Service!.CreateWindow(new(
    "tools", UiMountIds.Overlay, "My tools",
    new UiLayout(new UiRect(40, 40, 520, 280))));
if (!created.Success) {
    context.Log.Log(LogLevel.Warning, created.Error!.Message);
    return;
}
var window = created.Value!;
var label = window.AddLabel(new("status", "Ready", new(12, 54, 480, 36)));
window.AddButton(new("refresh", "Refresh", new(12, 104, 200, 44)), () => {
    label.Value?.SetText("Clicked");
});
window.AddTextField(new("search", "", new(12, 168, 480, 44)), text => {
    context.Log.Log(LogLevel.Debug, "Search text length: " + text.Length);
}, characterLimit: 256);
```

窗口 ID 在插件内唯一；控件 ID 在窗口内唯一。ID 允许 1–96 个 ASCII 字母、数字、点、短横线或下划线。宿主把窗口/动作 ID 限定为 `pluginId/localId`；两个插件可以同时使用 `tools`、`search` 等同名局部 ID。相同插件不同子作用域不能同时占用同一个窗口/动作 ID。窗口动作只能引用同一个插件上下文中的窗口，不能借相同 PluginId 跨子作用域引用别人的窗口。

控件位置相对于窗口左上角；内建标题占据窗口内 `x=12, y=8, height=32` 的区域，作者应从 `y>=48` 安排内容。`SetText` 是程序赋值，不触发 `changed`；原生输入框文本改变在下一个宿主帧采样，同一帧的多个字符变化可能合并为一次回调。文本上限 4096 个 UTF-16 code unit，输入框还受其 `characterLimit` 限制。

按钮创建原生 UGUI `Button`。已知构建中，框架只观察自有、仍存活的 `Button.Press` 在原调用成功返回后的激活，再由宿主主线程消费有界队列；每个控件每帧最多 8 次，超额丢弃。每次回调前重新检查窗口、作用域和模态焦点；失效或被遮挡的队列被丢弃，不在恢复后重放。该按钮不再走原始鼠标几何回调，避免双发。静态证据表明 PointerClick 和 Submit 共用该入口，但实际设备支持仍独立报告，不据此宣称手柄或全部键盘映射已验证。插件不取得原生指针或 UnityEvent 委托。

## 选择挂载点

`GetMounts()` 报告当前可用性、失效代次、所有权和失败原因。创建时重新解析，不能把旧查询当作持续有效的目标。

| ID | 实际路径 | 可用条件与所有权 |
|---|---|---|
| `framework.overlay` | 框架创建 `RizToolbox.OwnedOverlay` Canvas、GraphicRaycaster，ScreenSpaceOverlay、sortingOrder 31000 | 只拥有自己创建的 GameObject；窗口始终随场景边界销毁，Canvas 本身存活到模块释放 |
| `game.main-menu.canvas` | `GameManager.Instance.mainMenuControl.mainButtonCanvasGroup.GetComponentInParent(typeof(Canvas))` | 当前场景必须是 MainMenu，原始组件和 Canvas 有效、活跃且场景已加载；Canvas 须为屏幕空间并已有 GraphicRaycaster；只创建/销毁后代，不销毁原始 Canvas |

菜单 Canvas 通过游戏字段角色取得，既不全场景选第一个同名对象，也不是把第二个框架面板冒充另一个游戏挂载点。零候选返回 `TargetMissing`；类型/Canvas 模式不符返回 `UnsupportedSignature`。当前单一字段链本身不产生多个候选；未知挂载 ID 返回 `OperationUnsupported`。旧的 `UnityUiService` 自有 Canvas 不作为第二个游戏挂载点。

模态窗口仅支持 `framework.overlay`，确保它的原生 blocker 位于两个支持挂载点之上；在菜单挂载点请求 Modal 返回 `OperationUnsupported`。菜单普通窗口可以与 overlay 窗口并存。原生按钮/输入框要求游戏已有活动 EventSystem 和 currentInputModule；未准备时返回 `NotReady`，模块不创建或替换游戏输入系统。

`UiTheme` 目前允许 `LegacyRuntime.ttf` 或 `Arial.ttf` 内建字体名、8–96 的参考字号，以及可空 RGBA 前景/背景引用值。颜色须为有限的 `[0,1]`。字体实际加载失败会拒绝创建；自定义字体文件、外部视觉租约和 AssetBundle 尚未接入本服务。

## 坐标与缩放

| 空间 | 单位、原点与范围 |
|---|---|
| 屏幕 | 物理像素；左下角原点；`Screen.width/height` 和 Canvas.pixelRect 定义当前显示区域 |
| UI reference | 默认 1920×1080 参考像素；左上角原点、Y 向下；可显式设置 64–16384 的参考宽高 |
| 游戏/世界 | 未接入转换，不把 UI reference 坐标当作玩法或世界坐标 |

每个窗口使用 uniform fit：`scale=min(pixelWidth/referenceWidth,pixelHeight/referenceHeight)`，剩余区域居中留黑。`UiToScreen` / `ScreenToUi` 都以整个 reference 区域为坐标域，不是相对窗口；控件 Rect 才相对窗口。落在 letterbox 外缘或参考范围外的点返回 `InvalidArgument`。`GetViewport()` 返回实际比例、pixelRect、留白、分辨率，以及可空的 DPI；DPI 为 0/无效时保留 null，不假装获得显示器缩放系数，也不做未经验证的自动 DPI 补偿。

适配器把参考单位换成 Canvas RectTransform 的实际单位，并在布局或分辨率改变时更新位置、尺寸与字号；未改变的几何不逐帧重复设置全部控件。Canvas rect 与 pixelRect 宽高比不匹配、WorldSpace Canvas 均拒绝。点击命中使用 `RectTransformUtility.RectangleContainsScreenPoint(RectTransform,Vector2,Camera)`，相机来自当前 Canvas。非默认显示器、多显示器及特殊旋转/相机配置没有实机证据，仍属未验收范围。

## 登记动作、重绑和查看冲突归属

```csharp
var input = context.GetService<IInputActionService>(UiInputCapabilityIds.Actions);
if (input.Available) {
    var action = input.Service!.Register(new(
        "refresh", new InputBinding(InputDeviceKind.Keyboard, "F7"),
        InputActionContext.Menu, WindowId: "tools"), _ => {
            label.Value?.SetText("Shortcut");
        });
    if (action.Success)
        action.Value!.Rebind(new(InputDeviceKind.Keyboard, "F8"));
}
```

| 设备 | 已实现的独立探测/映射 | 未支持 |
|---|---|---|
| Keyboard | `Keyboard.current` 的具名 KeyControl getter 与 `wasPressedThisFrame`；A–Z、Alpha0–9、F1–F12、四方向、Escape、Tab、Return、Space、Backspace | 修饰键组合、连续 held/repeat、原始注入 |
| Mouse | `Mouse.current`、position control 的静态 `InputControlExtensions.ReadValueAsObject`、Left/Right/Middle down；按钮另采样 left-up | 滚轮、额外按键、鼠标注入 |
| Gamepad | 精确符号通过后 `SymbolVerified`；当前设备存在、added/enabled且完整数字采集成功后 `RuntimeAvailable` | 16个数字按钮，缺失/禁用/故障独立失效并重试；尚无真实手柄验收 |

手柄 `InputBinding` 使用位置名 `ButtonSouth/East/West/North`、`Left/RightShoulder`、`Left/RightTrigger`、`Left/RightStickButton`、`Start`、`Select` 和 `DpadUp/Down/Left/Right`，区分大小写。Trigger 是 Input System 按压阈值的数字边沿；不提供轴值、震动、多玩家设备选择或模拟输入。采集期间持有 current 设备与控件根，读前读后核对 added/enabled。设备丢失时旧手柄队列及代次失效，键鼠队列保留；重新出现后的新边沿可继续已登记动作。

`RuntimeAvailable` 只表示该进程中的 API 实际调用通过且有当前设备，不等于完整设备验收或任意游戏控制已接入。本轮实测发现旧 `Input.GetKeyDown` 调用抛出原生异常；后端已改用游戏实际采用的 Input System。键盘以精确具名 getter 取得 KeyControl，不使用枚举整数；鼠标通过 `Mouse.current` 的按钮边沿和 position control 的 `ReadValueAsObject` 取得经 ABI 验证的 Vector2，不猜状态缓冲区偏移。设备缺失保留探测状态，单个设备签名/调用失败独立标为不可用。

Global 在任何场景匹配；Menu 目前仅 MainMenu/FakeMainMenu/LevelList；Gameplay 目前仅 Level。未识别场景只匹配 Global。同一绑定在上下文重叠时拒绝；Menu 与 Gameplay 可共存，Global 与两者均冲突。不根据注册顺序让一个插件静默夺走另一个插件的键。错误为 `Conflict`，消息列出所有已有 `PluginId:ActionId`；`GetBindings()` 也提供完整归属快照。重绑先校验再替换，失败保留旧绑定。绑定只在本次作用域有效，不自动写配置文件。

打开模态窗口时，只有该窗口绑定的快捷键可以触发。关闭它后，焦点回到上一有效窗口。后台窗口的文本框即使还报告上一帧的编辑状态，也不会影响前台窗口的首个快捷键。当前窗口正在编辑文本，或游戏 EventSystem 当前选中的 UGUI/TMP 输入框正在编辑时，框架快捷键暂停派发。

绑定了 `WindowId` 的动作只在对应窗口位于焦点栈顶时分发。每次回调后还会重查焦点和作用域。鼠标指针位于框架窗口时，框架优先处理窗口里的控件。

**拦截范围是框架 broker。** 它不 Hook/消费游戏自己的 Legacy Input、InputSystem、原生键盘/手柄逻辑；游戏自己的轮询快捷键和原生弹层覆盖没有经过完整验证。原生 blocker 可参加 UGUI raycast，但不能据此宣称游戏输入已被完整拦截。按钮的语义激活遵循原生 UGUI 流程，框架自己的模态限制在派发前再次检查；游戏其他弹层之间的覆盖关系仍须实机检查。

## 调用游戏原始菜单导航

主菜单命令 `game.main-menu.activate-selected` 使用下列游戏调用链。

```text
GameManager.Instance : GameManager [static field]
  -> mainMenuControl : MainMenuControl [instance field]
  -> EnterCurrentButton() : System.Void [instance method]
```

它激活游戏当前选中的原始主菜单项，不自行指定页面字符串、改选中索引或略过原游戏流程。`GameManager` 本身没有从现有 dump 得到直接页面方法；`Rizline.SceneManager.StartNextScene` 虽在元数据中出现，但其字符串格式/前置流程未验证，因此没有发布任意页面切换 API。

`GetTargets()` 返回精确方法与前置：当前 MainMenu 场景；MainMenuControl 有效、活跃且场景已加载；`Working=true`、`allowMove=true`、`opLock=false`；`GameManager.Instance.sceneManager._lock=false`；没有框架模态/文本焦点。每次 Navigate 都重查。条件不满足返回 `NavigationUnavailable`；未知目标返回 `OperationUnsupported`。原始游戏方法正常返回只代表命令调用被接受，异步目标页是否打开必须另观察，不会在 Result 中伪造页面完成事件。该命令是单向操作，没有返回假的 Dispose 回滚租约。

### 提交当前官方 Play 按钮

`riz.navigation.menu` 从 0.2 起通过 `IGameNavigationService.GetTargets()` 枚举 `game.level-list.submit-selected-play`。插件在主线程收到玩家的明确操作后，可用同一 ID 调用 `Navigate`。此命令通过宿主的目标列表区分，使用已有 SDK 1.4.0 导航接口。r23 的只读选曲版本没有这个目标。

当前正式 `LevelList` 中，EventSystem 必须已经选中当前卡片上唯一、可交互且活跃的原版 Play 按钮。宿主核对原有 Submit 动作、持久监听及游戏窗口、触摸和转场锁，随后在同一次调用中复核目标和谱面，再提交给该按钮的原版 `Button.OnSubmit`。目标不就绪返回 `NavigationUnavailable`，目标在核对期间变化可能返回 `TargetExpired`。 [Unity Button](https://github.com/Unity-Technologies/uGUI/blob/main/com.unity.ugui/Runtime/UGUI/UI/Core/Button.cs) · [Unity InputSystem Submit](https://github.com/Unity-Technologies/InputSystem/blob/1.7.0/Packages/com.unity.inputsystem/InputSystem/Plugins/UI/InputSystemUIInputModule.cs)

成功返回表示原版 Submit 正常返回。通过后续 `RunStarted.ChartId` 确认实际开局和谱面。Steam 上的原版焦点、回调与开局仍待同一构建实测。

### 按已显示谱面提交官方 Play

SDK 1.6.0 提供 `IGameNavigationService.SubmitOfficialPlay(expected)`。`riz.navigation.menu` 0.3 的能力元数据把它列为 `submit-observed-play`。插件刷新界面时调用 `ReadCurrent()` 并保存当时向玩家显示的谱面快照。玩家明确确认播放后，在主线程把这份快照传给导航服务。

```csharp
static Result SubmitDisplayedChart(IPluginContext context, OfficialChartSelectionSnapshot displayed)
{
    var navigation = context.GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation);
    if (!navigation.Available || navigation.Service is null)
        return Result.Fail(navigation.Error ?? new OperationError(
            ErrorCode.CapabilityUnavailable, "Game navigation unavailable.", UiInputCapabilityIds.Navigation));
    return navigation.Service.SubmitOfficialPlay(displayed);
}
```

宿主逐项核对 `ChartId`、`SceneHandle`、`LevelListInstanceId` 和 `LevelCardInstanceId`。`ChartId` 使用 `StringComparison.Ordinal`，比较区分大小写。可选的 `PlayButton` 字段用于界面提示。实际提交仍以当下的原版按钮、EventSystem 焦点和游戏输入条件为准。

| 返回结果 | 插件处理 |
| --- | --- |
| `TargetExpired` | 当前身份与已显示快照不同，或目标在提交前变化。刷新显示，等待玩家再次确认。 |
| `InvalidArgument` | 需要谱面快照和非空白 `ChartId`。 |
| `NavigationUnavailable` | 当前无法提交，例如原版按钮未选中，或存在模态窗口、文本编辑焦点或游戏输入阻挡。 |
| `ScopeExpired` / `WrongThread` | 通过当前启用作用域在 Unity 主线程调用。 |

`SubmitOfficialPlay` 成功表示原版按钮处理函数正常返回。通过后续 `RunStarted.ChartId` 确认实际开局和谱面。直接调用 `Navigate("game.level-list.submit-selected-play")` 时，宿主提交调用时的当前选谱。

## 读取选曲页的当前官方谱面

SDK 1.8.0 的实验服务 `riz.navigation.official-chart-selection` 在 Steam Windows x64 `27110683` 提供按需读取。

- `ctx.Selection.ReadCurrent()` 仅查询曲卡和可选 Play 状态。
- `ctx.Selection.ReadSongScores()` 只访问当前原版曲卡，按原顺序复制各难度的信息与最佳成绩。通过 `Selection.ChartId` 找目前选择的难度。未游玩时 `Best` 为空。游戏会预先为每张谱面创建空成绩。曲目与难度标识都没写入、所有成绩字段都为初始值时，查分显示「暂无记录」。有游玩记录的 0 分会保留。`IScoreService` 与 `IDataSnapshotService` 的最佳成绩列表只包含有记录的谱面。要列出所有难度，请按谱面 ID 与曲库列表关联。原始完成率没有换算成百分比。读取期间发生选曲或场景切换时丢弃结果。本地列表占用曲卡时拒绝读取。
- 如需原版曲卡上的文字，调用 `ctx.Selection.ReadSongScores(includeDisplay: true)`。成功时 `Display` 包含选中难度的 `Score`、`Hit`、`Bad`、`Miss` 和 `Completion`，保留原版数字格式、分隔符和富文本。请用 `Best` 判断是否玩过这张谱。读取失败时可用无参调用取得数值，普通查分不会遍历标签。
- `ctx.Menu.AddSongSelectButton(id, title, callback)` 使用原版曲包栏。另须声明 `riz.scenes` 和 `riz.ui.windows`。标题最多 16 个字符。一个注册在每次进入选曲页后重新挂载，停用时移除。注册成功不保证当前场景已经显示按钮。版本或控件不支持时不会打开调试窗口。

完整示例见 [SongScores](../templates/author-kit/samples/SongScores/Plugin.cs)。

```csharp
var selection = context.GetService<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection);
var current = selection.Service?.ReadCurrent();
```

`ReadCurrent()` 需要在 Unity 主线程调用。正式 `LevelList` 页的当前卡片和谱面选项稳定时，读取返回官方 `ChartId`、场景句柄和 List/Card 实例标识。鼠标浏览和 EventSystem 焦点不影响谱面读取。场景不符、没有有效选谱或列表仍在换碟时返回 `NavigationUnavailable`，采样期间卡片或谱面身份变化可返回 `TargetExpired`。

`PlayButton` 单独返回。当前 EventSystem 可用，且能从卡片的两个原版路径唯一核实活动分区上的 Play 按钮及其 `PlayLevel` 持久监听器时，快照包含按钮实例标识和 `Active`、`Interactable`、`Focused`。`Focused` 表示 EventSystem 当前选中该按钮的 GameObject，未聚焦的已核实按钮仍可读。按钮缺失、分区未激活或 CanvasGroup 隐藏、路径冲突、监听器不符或 EventSystem 不可用时，`PlayButton` 为空，已核实的 `ChartId` 仍可读。

按钮读数用于观察 UGUI 状态。它们不证明射线可达、窗口无遮挡、难度解锁或关卡可启动。此接口不选择谱面或触发回调，宿主也不会在每帧扫描选曲页。 [已支持的原版导航命令](#调用游戏原始菜单导航)

## 查看原版菜单按钮状态

在游戏主线程调用 `ctx.Menu.ReadButtons()`。这与 `ctx.UI.ReadMenuButtons()` 使用同一份登记信息，需声明 `riz.ui.windows`。它只列出当前模组通过 `AddSettingsButton` 和 `AddSongSelectButton` 注册的按钮，不扫描其他原版控件。传入 `includeOtherMods: true` 需要开发会话和 `riz.developer.inspect`，否则返回 `CapabilityUnavailable`。

| 状态 | 处理方式 |
| --- | --- |
| `OutsideScene` | 当前场景没有目标入口。设置按钮适用于主菜单和选曲页，曲包栏按钮适用于选曲页 |
| `Waiting` | 还没尝试挂载或正在等待重试。保留注册，等界面加载 |
| `Attached` | 最近一次更新时已有控件。还要考虑页面可见性、遮挡、焦点和设备输入 |
| `Unavailable` | 本场景不再重试。检查版本、原版控件和注册参数，下一次切场景会重新判断 |

每行包含模组 ID、按钮 ID、标题、位置、目标挂点和最近失败码。成功或切场景时清除失败码。控件销毁后由原有界面更新负责失效与重建。释放登记或停用模组后，下一次读取不再列出该项。已取得的快照保持原值，不持有 Unity 对象。

## 按需查看原版界面层级

开发会话中，可使用 `ctx.UI.ReadUiChildren()` 查看已适配的根节点。需要 `riz.ui.windows` 与 `riz.developer.inspect`。在主线程调用，返回值不包含原生指针、控件的文本内容或输入值。开发面板的[层级浏览](../templates/author-kit/README.md#查看原版控件)使用相同的接口。

```csharp
var ui = ctx.UI;
var roots = ui.ReadUiChildren();
if (roots.Value is { Children.Count: > 0 } scene)
{
    var page = ui.ReadUiChildren(scene.Children[0]);
    if (page.Value is { } branch)
    {
        foreach (var node in branch.Children)
            ctx.Log.Log(LogLevel.Info, $"{node.Name}  {node.Component}  {node.ChildCount}");
    }
}
```

- 每次最多返回八个直接子项。下一页传 `ui.ReadUiChildren(page.Parent, page.Offset + page.Children.Count)`，仅当新偏移量小于 `page.Parent.ChildCount` 时请求。
- 原样传回同一个作用域拿到的节点。复制记录、跨模组传递、路径被替换或场景切换后会返回 `TargetExpired`。请从根重新读取。最多进入十六层。
- 主菜单可看菜单和设置，选曲和结算可看主画布和底部提示，普通游玩可看控制器所属的两个同名画布。只显示受支持的入口。`Component` 是识别到的主要类别，`Interactable` 仅在确认原版控件支持交互时有值，实际点击还取决于遮挡、焦点和输入设备。

## 游玩 HUD 和暂停菜单

在 `Level` 中，`ctx.UI.AddHudSection` 只处理明确处于游玩的快照，`ctx.UI.AddPauseSection` 只处理原版控制器确认暂停的快照。两者使用 `riz.ui.windows`，同时需要 `riz.runs.read` 或 `riz.runs`。详见 [Creator 示例](../templates/author-kit/README.md#在游玩和暂停时显示连击)。

- 注册成功表示宿主接受了回调。只有本局、场景和原版控件都匹配才会显示。无活跃注册时不会为该区域读取局内统计。
- 两个画布同名。游玩时通过左右计分栏找到游戏界面，暂停时从当前控制器的暂停菜单找到曲名。各自复制曲师文字，沿用原有字体和层级，禁用富文本和射线命中。暂停页保留原有导航顺序。
- 每处最多注册四项。同一项最多三行，每行最多 44 个 UTF-16 代码单元，含换行的整段最多 140 个。分配时每项先保留一行，余量按注册顺序分配。返回 `null` 或空白可隐藏该项。异常与非法文本只影响该项。
- 运行时每次采样只读取一份统计。暂停状态未知、离开本局、画布已销毁、位置过窄或回调期间发生换局时，撤下旧内容。未核对原版布局时不打开独立窗口。首次挂载后读取原版文本和 `UnityEngine.TextAnchor`，确认控件保留了提交的内容和对齐方式。[Steam 27110683 两局实测](validation/steam-27110683-practice-pause-20261222/)覆盖了独立模组的游玩、暂停与继续，以及练习工具在暂停页同时提供原因。实际排版和遮挡仍待目视核验。

## 查看文字挂载状态

已注册文字却没有显示时，在主线程调用 `ctx.UI.ReadTextSections()`。需要声明 `riz.ui.windows`。按 `PluginId`、`Location` 和 `Id` 一起定位，同一个模组能在 HUD 和暂停页都使用 `combo`。停用模组或释放注册后，新快照不再包含它。

| 状态 | 含义和处理方法 |
| --- | --- |
| `Waiting` | 当前界面未激活、没有可用的本局数据，或本次注册尚未参与排版。进入对应界面后再查。 |
| `Hidden` | 回调返回了空白文字。检查显示条件。 |
| `Attached` | 最近一次更新已挂载。比较 `AttachedLines` 和 `RequestedLines`，把重要内容放在第一行。 |
| `OutOfSpace` | 结算摘要放不下这段文字。缩短内容，官方谱面结算共享 64 个 UTF-16 代码单元，本地谱结算共享 36 个，段落之间的三个空格也计入长度。 |
| `FormatFailed` | 回调抛错或文字格式不符合要求。先查看 `FailureCode`，并确认返回的是纯文本。 |
| `Unavailable` | 原版控件挂载或回读失败。检查错误码和当前版本支持情况。 |

`GameplayHud` 和 `PauseMenu` 交替显示。通过 `ctx.Results.AddSection` 注册一次即可。官方曲目进入结算时，显示位置为 `Result`。本地谱打开原版结算页后，摘要排在曲师名之后，显示位置为 `LocalResult`。重试或返回时，宿主撤回本次显示状态。已获取的快照不会随之后的界面切换而变化。

查询只复制上次更新的状态，不调用格式化函数，也不扫描游戏对象。在文字回调中查询会返回 `NotReady`，可放到下一帧或诊断按钮的点击回调中。挂载状态无法判断画面遮挡。开发模式下声明 `riz.developer.inspect` 后可传 `includeOtherMods: true`，F10 的「界面」页也使用这个接口。结果不包含模组显示的实际文字、异常详情或 Unity 对象。

## 失效、清理与预算

活动场景 handle/name 身份改变（即使名字相同但 handle 不同）会销毁两类挂载点上的全部窗口和焦点，绑定旧窗口的动作随之失效。原始菜单对象销毁后不复用旧窗口句柄。插件/子作用域失效先阻止回调，随后逆序释放动作与窗口；控件回调、焦点、原生根和 GameObject 同时撤销。销毁前对自有 GameObject 执行 `SetActive(false)`，避免等待 Unity 延迟 Destroy 时继续遮挡。只在当前 EventSystem 选中对象仍属于本窗口时还原仍存活的前一个选择；嵌套窗口中移除低层窗口会转交其恢复链。原生恢复链尚待实机验证。

失败的动作回调被移除，失败的按钮/文本回调被隔离，并记录带插件/窗口 ID 的日志。一个资源或日志 sink 抛错不阻止其他资源清理。窗口上限为全局 64、每插件 16；每窗口 128 个控件；动作上限全局 512、每插件 128；超限返回 `QuotaExceeded`。离线 100 轮创建/释放检查验证 View 不保留已释放窗口/动作；它不是原生 GC、显存或帧时间压力验收。

## 宿主接入与验证

[UiInputModule](../src/RizToolbox.Adapter/UiInput/UiInputModule.cs) 是独立 `IAdapterModule`：

```csharp
RegisterModule(new UiInputModule(api, main, log, events));
```

模块登记自有 UI、输入动作、菜单导航和官方谱面读取四个 experimental 0.1 scoped 服务。module 自己订阅一次宿主 FrameUpdate；ModuleManager 的一秒探测周期不能充当输入帧周期。Release 移除订阅并清理服务。新增 UI 只修改自有对象，借用游戏 Canvas 不通过 B08 修改原始属性；菜单命令则明确标为单向操作。旧 IUiService 和旧 panel 纹理能力继续走原路径。

```powershell
dotnet run --project tests/RizToolbox.UiInput.Tests/RizToolbox.UiInput.Tests.csproj -c Release
```

2026-10-20：**39/39 通过**。检查使用真正的 UiInputService、InputActionBroker、PluginHost 和 scoped DispatchProxy；仅 native backend 为 fake。覆盖双插件局部 ID、双挂载点的可用/缺失拒绝、独立设备拒绝、冲突所有者、重绑原子性、嵌套焦点和文本抑制、回调重入/故障、鼠标窗口层级、场景和对象重建、清理异常、重复释放、坐标/布局、模块帧订阅，以及精确 Vector3 ABI 和任意同形结构拒绝。新增 6 项覆盖原生激活队列的一次性消费、几何去重、旧窗口/场景隔离、模态丢弃、回调中打开模态及队列上限。

元数据候选、工具限制及 Evidence→Finding→Path 见 [初次实现证据](validation/ui-input-20261020/metadata-evidence.md)及[原生按钮静态证据](validation/runtime-unified-20261020/owned-button-static-proof.json)。最新实机证据单独绑定包清单。剩余真实验收包括两个插件在 actual menu Canvas 与 overlay 上共存、焦点归还、游戏原生弹层与所有独立设备范围、分辨率/DPI、20 轮场景与启停资源趋势。没有完整证据，不勾选 B14。

## 原版设置和列表弹窗

- `ctx.Menu.AddSettingsButton` 可在 Steam 27110683 的主菜单（`MainMenu` 或 `FakeMainMenu`）和选曲页（`LevelList`）挂载。登记一次，场景切换时自动移除旧按钮并重新查找原版设置。`AddSongSelectButton` 仍只在选曲页提供。
- 主菜单使用常驻的 `SettingCanvas`，选曲页使用 `LevelListControl.settingsControl`。两处都核对原版四个页签、父画布和横向布局。主菜单在未激活的临时父节点下复制 `GameplayTabItem`，只替换副本的点击事件和本地化组件，恢复可点击状态。选曲页继续使用没有监听器的 `DiscTabItem`。原版的页面、按钮数组和原有监听器保持不变。
- 模组启停、设置变更和开发重载只在未游玩的主菜单、选曲页接受。切场景、新开局或目标变化后，旧确认不再生效。主菜单可查看本地谱详情和已有本地成绩，定位曲卡需要先进入选曲页。
- `ctx.UI.ShowMenu` 在游戏双选弹窗内提供 1 至 4 行。`UiMenuPrompt.Selected` 与回调下标均从零开始，点击行或使用原版上下动作改变选择。只有原版确认才提交下标，原版取消传入 `null`。释放和切场景会丢弃待处理的回答。菜单在调用回调前移除自己的行和输入焦点。
- 弹窗切换时先等待原动画退出。`Conflict` 也可能表示其他窗口占用，不能强行关闭别人的弹窗。普通 `ShowChoice` 句柄由调用者在回答后释放。无原版挂点时不生成替代面板。
- 静态检查见 `scripts/diagnostics/check_stock_local_ui.py`。它只核对指定版本的序列化资源，不替代真实分辨率、焦点和手柄验证。

### 模组自己的开关与列表

`ctx.Settings.AddToggle(id, label, defaultValue)` 使用 `riz.mods.installed`，不需要原版设置读取服务。返回的 `IModToggle` 在所属作用域结束时撤回，模组也可主动 `Dispose`。仅在需要执行功能时读 `Value`。完整示例见 [JudgementAnalysis](../templates/author-kit/samples/JudgementAnalysis/Plugin.cs)。

`ctx.Settings.AddChoice(id, label, defaultValue, items)` 在同一菜单提供 2 到 4 个选项。每项使用稳定 ID 和最多 32 个字符的标签，默认值应与其中一个 ID 完全相同。宿主在注册时复制选项，保存时只写所选 ID。撤回后 `IModChoice.Value` 返回 `null`。开关与列表在同一模组内共用 32 个位置和不区分大小写的设置 ID。

管理端读取 `ReadSettings(item)`。本次开发预览以此替换 `ReadToggles`。对 `ModToggleSnapshot` 调用 `RequestToggleAsync(row)`。对 `ModChoiceSnapshot`，先用 `ShowMenu` 展示列表，按 `Value` 选中当前项。确定新选项后，将原快照及新 ID 传入 `RequestChoiceAsync(row, itemId)`。示例见 [ModManager](../templates/author-kit/samples/ModManager/Plugin.cs)。

宿主展示真实的目标、ID、变更方向和请求方，沿用启停共用的确认流程。原版弹窗回调只记录答案，在之后的宿主帧检查场景、实例、注册号、修订和保存值。取消、选项撤回、保存失败或过期时不改变当前值。只有成功写入目标模组自己的配置后才更新值并返回新快照。不要在游戏线程阻塞等待。
