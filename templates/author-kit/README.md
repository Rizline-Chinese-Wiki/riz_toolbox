# RizToolbox 插件作者包使用说明

这个压缩包里已经放好了当前版本的 SDK（1.8.0）、项目模板、示例源码和 NuGet 源配置，不用编译宿主仓库就能直接写插件或做自制谱曲包。

**前置要求**：安装 [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)。

---

## 查看模组运行情况

在 Developer 模式下启动游戏，执行 `./Get-RizCapabilities.ps1 -GameDirectory $game -Overview`。用 `-Overview -Json` 可在输出的 `overview` 中取到当前场景、局次和原版对象观测、最近 16 条事件、模组错误、资源数和耗时。50 ms 以上的次数按会话累计，P95、P99 和峰值来自最近的采样窗口。

离线查看可传 `-StatusPath <运行期间保存的 status.json>`。能力历史只保留版本与支持状态。未启动的功能不会因查看而启用，缺少观测时请勿推断对象不存在。

## 一条命令创建、编译和打包

在解压目录打开 PowerShell 7.2 或更新版本，安装 .NET SDK 8。SDK 包随工具包提供。第一次还原 .NET 6 目标包时可能需要联网。

```powershell
./New-RizMod.ps1 -Project ./MyMod -Id wiki.my-mod
./New-RizMod.ps1 -Project ./MySong -Id wiki.my-song -Template riz-song
./New-RizMod.ps1 -Project ./samples/LiveInfo
```

编辑源码后，重新调用 `./New-RizMod.ps1 -Project ./MyMod` 即可。压缩包输出到项目的 `bin/packages`。需要部署时加 `-GameDirectory $game`，其中 `$game` 指向已安装框架的游戏目录。命令会保留已有同名模组。按模板保留项目名、程序集名和入口类，附加资源放在 `assets/` 下。

在 `samples` 目录中试用 `./New-RizMod.ps1 -Project ./samples/SongBrowser`。SongBrowser 和 Theme 直接包含 Basic 版的对应实现源码。启用前先停用对应的 `basic.song-scores` 或 `basic.theme`，两份实现会互斥。前者可以用 `diff:ez sort:score` 搜索，输入当前页行号后点 **Select row**，核对原版卡片再点 **Play EZ**。后者演示按作用域覆盖并恢复原版菜单颜色。

其他示例也在 `samples`。LiveInfo 读取游戏显示值，JudgementAnalysis 排除无效偏差，HookMonitor 关联原版调用前后，PlayKeys 注册 F6 暂停或继续、F7 重试。启用前确认按键没有被其他模组占用。

## 开发中替换托管代码

在 Developer 模式下关闭验证插件。普通插件模板在 `plugin.json` 里设置了 `"reloadable": true`。这个选项只用于目录名等于插件 ID、文件只有原始清单和一个不超过 32 MiB 的托管 DLL 的外部插件。程序集从内存加载。资源文件、第三方私有库或依赖清单有变化时，移除这个选项，关闭游戏后按常规方式重新部署。

先备份旧 DLL。每一步都检查返回对象的 `Succeeded`，失败时停下并查看 `Receipt.errorMessage`。运行中重载会被拒绝。**清单和入口保持不变**，只更新已经停用的模组自己的 DLL。

```powershell
./Send-HostCommand.ps1 -GameDirectory $game -Action disable -PluginId wiki.my-mod -WaitSeconds 20
# 用新编译的 MyMod.dll 替换 mods/wiki.my-mod/MyMod.dll 后，执行以下命令
./Send-HostCommand.ps1 -GameDirectory $game -Action reload -PluginId wiki.my-mod -WaitSeconds 20
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId wiki.my-mod -WaitSeconds 20 -AwaitActivation
```

重载只更换内存中的托管实例，磁盘文件由作者管理。校验失败会保留旧实例。成功后旧加载上下文进入卸载流程，新实例保持停用，直到明确启用。若收到超时，先查 `command-result.json`，避免重复请求。示例中的命令在作者包根目录运行，源码仓库中脚本位于 `scripts/`。

## 一、写出你的第一个插件

1. 解压本包，在**包含本 README 的目录**打开 PowerShell。
2. 依次执行下面 4 条命令，创建一个叫 `WikiHello` 的示例插件（启用后会读取当前场景并监听场景切换）：

```powershell
dotnet new install ./templates/riz-plugin
dotnet new riz-plugin --name WikiHello --PluginId wiki.hello --output ./WikiHello
dotnet restore ./WikiHello/WikiHello.csproj --configfile ./NuGet.Config --packages ./.packages
dotnet build ./WikiHello/WikiHello.csproj -c Release --no-restore
```

3. **关闭游戏**，把 `WikiHello/bin/Release/net6.0/` 里的 `WikiHello.dll` 和 `plugin.json` 复制到游戏目录的 `BepInEx/RizToolbox/mods/wiki.hello/`。
4. 启动对应版本的 RizToolbox 宿主，按生成项目里的 `README.md` 发送启用命令即可。

### 插件用到了第三方库怎么办？

请先移除清单中的 `reloadable` 再添加私有库。如果插件依赖了自己的第三方 NuGet 包（比如 `Newtonsoft.Json`），构建时加上 `-p:CopyLocalLockFileAssemblies=true`，然后把生成的第三方 DLL 一起放到 `WikiHello.dll` 和 `plugin.json` 旁边即可。

> 注意：**不要**把 `RizToolbox.Sdk.dll`、宿主 DLL 或 .NET 系统库拷进插件目录，这些由宿主统一提供。

### 包内其他目录

- `sdk/`：本次构建的 `RizToolbox.Sdk` 编译引用包（`NuGet.Config` 已自动指向这里，其他第三方包仍从 NuGet 下载）。
- `examples/source/` 与 `examples/packages/`：示例插件的源码与已编译成品，可直接参考。

---

## 二、制作和浏览 LOCAL 自制谱曲包

### 导入成品示例曲

如果想先看效果，可以在 GitHub Actions 的 Windows 构建页面下载 **`TideSignal-LOCAL-Mods.zip`**（里面自带示例曲 `demo.tide-signal` 和选曲窗口 `tools.local-catalog`）：

1. 关闭游戏，把压缩包里的两个文件夹解压到 `<游戏目录>/BepInEx/RizToolbox/mods/`。
2. 启动游戏，按下面的“启用并查看曲目”步骤分别启用 `demo.tide-signal` 和 `tools.local-catalog`。

> 目标为 Steam 27110683、框架 0.4.0 和 SDK 1.8.0。普通包支持注册、浏览与选谱。旧版引擎候选包有独立的版本限制，请勿混装。

### 用模板做自己的自制谱曲包

`riz-song` 模板自带一首示例曲（含谱面、音频、封面）。建议先原样编通，再替换 `assets/` 里的文件并改 `Plugin.cs` 中的曲目信息：

```powershell
dotnet new install ./templates/riz-song
dotnet new riz-song --name MyTrack --PluginId indie.my-track --output ./MyTrack
dotnet restore ./MyTrack/MyTrack.csproj --configfile ./NuGet.Config --packages ./.packages
dotnet build ./MyTrack/MyTrack.csproj -c Release --no-restore
```

安装曲包和选曲窗口（先关闭游戏）：
1. 把 `MyTrack/bin/Release/net6.0/` 里的 `MyTrack.dll`、`plugin.json` 和整个 `assets/` 放到 `<游戏目录>/BepInEx/RizToolbox/mods/indie.my-track/`。
2. 把本包的 `tools/tools.local-catalog/` 整个复制到 `<游戏目录>/BepInEx/RizToolbox/mods/`。

### 启用并查看曲目

在作者包目录打开 PowerShell 7.2 或更新版本，启动游戏后执行以下命令。把路径和曲包 ID 改成自己的配置。

```powershell
$game = 'D:/SteamLibrary/steamapps/common/Rizline'
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId indie.my-track -WaitSeconds 30
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId tools.local-catalog -WaitSeconds 30
```

- 第一条命令如果返回 `waiting`，说明宿主已经记住了启用请求、正在等依赖能力就绪，接着把第二条也跑完即可。
- 查看 `<游戏目录>/BepInEx/RizToolbox/status.json`，等两个插件在 `plugins` 列表里都变成 `State: 2`（已启用）。
- 在 **LOCAL catalog** 窗口选择 **Tide Signal** 和 **Easy**。当前普通包仅能浏览和选谱，显示 **Browse only**。用 `ILocalCatalogSelectionService.CheckPlaySupport()` 查询宿主是否支持开局。曲包无需声明工坊替换权限。

替换成自己的谱面/音频/封面的具体格式要求，以及没看到曲目时的排查步骤，见生成项目里的 `README.md`。
