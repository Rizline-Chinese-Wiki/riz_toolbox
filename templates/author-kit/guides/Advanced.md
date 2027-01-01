# 进阶示例

[返回 Creator](../README.md)　·　请在解压后的 Creator 根目录运行命令。

[离线调试 BepInEx 插件](#离线调试-bepinex-插件)　·　[BepInEx 只读示例](#bepinex-只读示例)

## 离线调试 BepInEx 插件

在 Windows x64 上使用 BepInEx 6 IL2CPP `6.0.0-be.789` 的解压目录。下面的命令在 Creator 根目录运行，`$bep` 下应有 `core\BepInEx.Core.dll`。插件项目放在空目录。请只编译、运行可信项目，单独的进程仍有当前用户的文件和网络权限。

```powershell
$bep = 'D:\Tools\be.789\BepInEx'
.\riz.cmd new .\Signal --template be789 --id studio.signal
.\riz.cmd check .\Signal --from $bep
.\riz.cmd dev .\Signal --offline --from $bep
```

第一次编译时，Creator 会从随包目录读取 RizToolbox SDK 并核对文件指纹。若本机缺少 .NET 6 目标引用包，.NET SDK 会通过 NuGet 下载。`--offline` 指模拟游玩事件，无需启动游戏。

首次运行时，第一局会输出 `My observer started offline-1`、`My observer finished offline-1: 400000` 和 `My observer timing offline-1: Fast 3, Late 1`。第二局没有判定统计，输出 `My observer timing offline-2: unavailable`。

打开 `Signal\Plugin.cs`，找到 `RizEvents.RunFinished`。示例用 `AssociatedWithObservedStart` 确认结算对应已观察到的开局，再从本局的 `result.Timing` 读取 Fast 和 Late。`null` 表示未采集到统计。只有记录明确给出零次时才显示 `0`。用 `--replay` 或 `--follow` 时，统计来自会话记录。

每次 `dev` 启动独立进程，由 be.789 加载作者的 `BasePlugin` 和随包的 Settings、Sessions、Summary。两个模拟局次共用 SDK 的场景、开局和结算事件。命令不会启动游戏，也不会扫描 `$bep\plugins` 或读取那里的配置。

- 在 `plugin.json` 编辑 ID、版本和依赖。Creator 生成 `BepInPlugin` 和 `BepInDependency`，无需在代码重复填写。离线进程可依赖三个随包观察插件。
- 配置保存在 `Signal\obj\riz-be789\config\studio.signal.cfg`。将 `ShowRunId` 改成 `false` 再运行，开局消息将隐藏局次编号。只有成功的会话才会保存配置。
- `check` 核对项目声明，加 `--from` 时校验 be.789 文件。`build` 会编译并检查组件。`pack` 收录插件 DLL、清单和明确声明的私有库。同名归档会被保留。请更换版本号或输出目录后重试。
- 若插件回调抛错，其他观察者仍可收到事件。命令最终返回失败，控制台会标出异常。

### 读取另一个观察插件的设置

在 `Signal/plugin.json` 的 `dependencies` 数组里加入 `"riz.observer.settings"`。在 `Plugin.Load()` 里就能读取 be.789 已经加载的同一个设置实例。

```csharp
var settings = RizObservers.Settings;
RizEvents.Report($"Typed ShowScore={settings.ShowScore}");
```

再运行 `.\riz.cmd dev .\Signal --offline --from $bep`。首次使用默认配置时，输出应包含一次 `Typed ShowScore=False`。示例读取设置开关，不会修改它。

Creator 在编译时按清单生成 `RizObservers`。可以直接依赖的三个插件为 `riz.observer.settings`、`riz.observer.sessions`、`riz.observer.summary`，对应属性为 `Settings`、`Sessions`、`Summary`。只声明 Summary 时不会生成 `RizObservers.Settings`。请在 `Load()` 或之后的回调中使用这些属性。随包观察插件的 DLL 由离线宿主提供，不打入作者的 ZIP。此功能仅适用于 Creator 的 be.789 离线会话。旧预览工程请使用新版 `riz new` 生成的 `.csproj`，其中包含按依赖启用的程序集引用。

### 同时验证一个 SDK 模组

```powershell
.\riz.cmd new .\Companion --template mod --id studio.companion
.\riz.cmd dev .\Signal --offline --from $bep --with .\Companion
.\riz.cmd build .\Signal --from $bep
.\riz.cmd pack .\Signal --from $bep --output .\out
```

`--with` 编译指定的独立 SDK 项目，通过正式加载器和 PluginHost 启停。快照支持 `ctx.Game`、`ctx.Run` 和 `ctx.LiveRun`。通过 `ctx.Events` 订阅 `RunStarted` 与 `RunFinished`，可以与观察插件的同一局次记录对照。UI、输入和 Unity 对象需要真实游戏。普通 SDK 项目加上 `--preview` 即可预览[游玩和暂停文字](SDK.md#在游玩和暂停时显示连击)及[结算文字](Development.md#预览两次结算)，无需 BepInEx。

### 试跑收到的插件 ZIP

如果拿到的是上一步生成的 `studio.signal-1.0.0-be789.zip`，可以直接核对和试跑。无需解压，也无需原工程。先指定 be.789 所在目录。

```powershell
$bep = 'D:\Tools\be.789\BepInEx'
$zip = '.\out\studio.signal-1.0.0-be789.zip'
.\riz.cmd doctor --package $zip --from $bep
```

检查会核对清单、入口 DLL、随包依赖和私有库，列出 ZIP 及各文件的 SHA-256。加 `--json` 可读取 `entryAssembly`、`dependencies` 和 `requiresNativeConsent`。不加 `--from` 时按普通 Player 包检查，开发包会被拒绝。

确认来源可信、指纹与作者提供的一致后再运行。检查通过只说明格式与依赖匹配。插件运行时拥有当前用户的权限。

```powershell
.\riz.cmd dev $zip --offline --from $bep
```

看到 `Completed 2 synthetic runs.` 表示完成两局模拟。加 `--with .\Companion` 可同时编译并运行自己的 SDK 项目。若包中声明了原生库，每次试跑都要额外加 `--allow-native`。ZIP 试跑使用临时配置，结束后清理。需要反复修改配置时请改用源码项目。

`*-be789.zip` 仅供开发验证。普通 Player 不会导入该归档。第三方 BepInEx 插件、原生库和 Unity 绑定仍未在 Player 开放。验证随包观察插件的实际游戏回调请看[只读示例](#bepinex-只读示例)。

### 用游戏记录回放一次重试

如果问题只在某一局发生，可以把这次游玩的场景、开局和结算事件交给模组重放。无需再次启动游戏。请保留本次 `BepInEx\RizToolbox\diagnostics` 下的会话目录，里面有 `session.json` 和以 `events-000001.jsonl` 开头的一组日志。等游戏退出后再读取。

在 Creator 目录中将 `$session` 换成这次会话的完整路径，先用第一篇教程里的 TimingDemo 查看结算文字。

```powershell
$session = 'D:\Rizline\BepInEx\RizToolbox\diagnostics\会话目录名'
.\riz.cmd dev .\TimingDemo --offline --preview --once --replay $session
```

检查两个模组是否收到同一局的事件，可以加 `--with`。下面使用上文的 be.789 开发包与 SDK 项目。也可以把 ZIP 路径改成源码项目目录。

```powershell
.\riz.cmd dev .\out\studio.signal-1.0.0-be789.zip --offline --from $bep --with .\Companion --replay $session
```

重试后看新一局的 `RunId`。已关联的开局和结算使用同一编号，不同局使用不同编号。末尾的 `Replayed 10 events, 2 starts and 2 results.` 表示回放了 10 个事件，其中有两次开局和两次结算。缺少结算时只发出已记录的事件。没有 Fast/Late 的记录仍显示缺少数据。

回放按记录顺序执行，适用于排查回调、局次关联和结算格式。它跳过没有记录的操作，不还原逐帧速度、暂停按钮、音符或 Unity 界面。当前读取 0.4.0 / Steam 27110683 的诊断格式，最多四个事件文件，每个不超过 1 MiB。缺少开头、跨会话混用、场景跳号、末行写入不完整或结算记录矛盾时会报错。请只在本机对可信模组使用，公开反馈时避免上传整份个人日志。

### 边玩边查看回调

进入游戏主菜单后，在 Creator 目录打开终端。把 `$game` 改成包含 `Rizline.exe` 的目录，启动已创建的 TimingDemo。

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Rizline'
.\riz.cmd dev .\TimingDemo --follow $game
```

看到 `Loaded SDK mod` 后开始游玩。结算时终端会分别预览原版结算区域和本地结算摘要的文字。收到完整的判定统计才显示 Fast 和 Late。游戏窗口中的显示保持原样。

要核对重试前后的局次编号，可同时观察 be.789 插件和独立 SDK 模组。沿用上文的 `$zip` 和 `$bep`，也可以将 `$zip` 改成观察插件项目目录。

```powershell
.\riz.cmd dev $zip --follow $game --from $bep --with .\Companion
```

- 支持 Standard 和 Developer。Creator 从本次启动的日志开头读起，随后只处理追加的完整行。每次重试观察新的开局编号。写入或刷新日志可能略有延迟。
- 关闭游戏后，终端会读完最后一批事件并退出。也可以按 Ctrl+C 停止观察。启动另一场游戏后要重新运行命令。会话已结束时用上面的 `--replay`。
- 观察只转发场景、开局和结算。不会安装模组、启动游戏、切换 Player 模式或把第三方 DLL 载入游戏。只运行可信项目。声明原生库的插件仍需为本次运行指定 `--allow-native`。
- 日志轮换已删除开头时，请在下一次启动后尽早连接。若发现跨会话的记录或缺失的场景，观察会停止，已送达的回调无法撤销。

### 调用自己的 C++ 库

这个例子在两次模拟结算中计算离 750,000 分还差多少分。C# 读取结算事件，把两个整数交给 C++，只记录计算结果。需要 Windows x64、Visual Studio 的 C++ x64 工具和上文的 `$bep`。在 **x64 Developer PowerShell** 中进入 Creator 根目录，阅读生成的源码后再编译。

```powershell
.\riz.cmd new .\ScoreGoal --template be789-native --id studio.goal
.\ScoreGoal\Build-Native.ps1
.\riz.cmd check .\ScoreGoal --from $bep
.\riz.cmd dev .\ScoreGoal --offline --from $bep --allow-native
.\riz.cmd pack .\ScoreGoal --from $bep --output .\out
```

首局 400,000 分，日志会显示 `Points to goal for offline-1: 350000`。次局 800,000 分，对应 `offline-2: 0`。可以在 `dev` 命令末尾加 `--with .\Companion`，对照 SDK 模组收到的同一局成绩。

- 模板中的 `Build-Native.ps1` 只编译示例的 `RizScore.cpp`，并把 `RizScore.dll` 的 SHA-256 写入 `plugin.json`。修改 C++ 后要重新运行脚本，再启动新的开发进程。
- 自己的库放在项目目录的 `native/win-x64` 下。把每个 DLL 的文件名和摘要写入 `nativeDependencies`，例如 `[{ "file": "RizScore.dll", "sha256": "填写 64 位十六进制摘要" }]`。可用 `(Get-FileHash .\native\win-x64\RizScore.dll).Hash` 查看摘要。
- 每个项目最多 8 个带导出函数的原生 x64 DLL，每个不超过 16 MiB。使用独立文件名，避免与系统 DLL 同名。每个库通过 `[DllImport("RizScore.dll", ExactSpelling = true)]` 这样的直接声明使用。声明和编译结果必须一致。请把额外的第三方依赖静态链接到自己的 DLL。
- `check` 只校验清单和文件。`build`、`pack` 会调用项目构建脚本。在 `dev --offline` 中，每次都要显式传入 `--allow-native`。子进程重新校验文件，首次调用才载入，退出时结束本次会话。该选项不写入玩家配置。
- **只编译和运行可信源码**。文件摘要用于核对版本。子进程拥有当前用户的系统权限，原生代码故障可能终止整个调试会话。示例采用 `scorePolicy: isolated` 和 `reloadable: false`，不访问游戏成绩。Player 的「导入 ZIP」会拒绝这种开发包。

## BepInEx 只读示例

这三个示例用于验证同一个启动入口下的配置、依赖和游戏事件。仅适用于 Windows x64、Steam 27110683 和 BepInEx 6 IL2CPP `6.0.0-be.789`。普通 SDK 开发与游玩无需这项功能。

先退出游戏，按上节启用开发面板。如果曾从 be.789 迁移，工具会查找原来的 `BepInEx/core`。全新安装可以用 `--from` 指向另一份已解压的 `BepInEx` 目录，无需把启动文件复制到游戏里。两种方式任选一种。

```powershell
.\riz.cmd dev --bepinex on
.\riz.cmd dev --bepinex on --from 'D:\Tools\be.789\BepInEx'
```

下次启动后，按 F10 打开「模组」查看状态。在 `BepInEx/RizToolbox/toolbox.log` 中搜索 `[be.789]`。如果调整过日志级别，设为 `Info` 才会显示观察记录。

| 项目 | 观察内容 |
| --- | --- |
| `Settings` | 通过 BepInEx 配置服务读取 `Report.ShowScore`，默认关闭 |
| `Sessions` | 订阅场景变更和开局事件，记录场景代次及局次编号 |
| `Summary` | 声明对 Settings 的依赖，只为已关联到开局的结算按配置记录分数 |

要在本地日志中显示分数，请退出游戏，打开 `BepInEx/RizToolbox/observers-be789/config/riz.observer.settings.cfg`，在 `[Report]` 段设置 `ShowScore = true`，再重新启动。

`advanced/be789` 里有对应的三个项目和编译引用。下面命令会同时构建 Summary 所依赖的 Settings。编译使用解压后的官方 `core` 目录和本包的 SDK。

```powershell
$core = 'D:\Tools\be.789\BepInEx\core'
dotnet build advanced/be789/Sessions -c Release "-p:BepCore=$core"
dotnet build advanced/be789/Summary -c Release "-p:BepCore=$core"
```

当前 Player 只加载随该版本编译的三个示例。自行编译的 DLL 仅供学习和离线开发。未经验证的第三方插件、游戏类型绑定及原生库仍未开放。请保留 `.riz-toolbox/observers-be789.json`。有额外文件、DLL 被修改或记录版本不符时，本次运行会跳过观察插件。

退出游戏后运行 `.\riz.cmd dev --bepinex off` 可单独移除观察组件。关闭开发面板、卸载 Player 或更新到不同的启动器时也会移除。示例配置保留，升级后需要再次启用。
