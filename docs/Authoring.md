# 从模板编写独立插件

面向 Windows x64、Steam 27110683、框架 0.4.0 和 SDK 1.8.0。插件只引用 SDK，运行时由宿主提供实现。插件目录中请勿附带 SDK、Core、Runtime、Adapter、Hosting 或 Loader DLL。

## 从 Creator 开始

只需要在保存时检查编译结果，可以对新建的 Fast/Late 模组运行 `riz dev TimingDemo --offline`。它与[连接游戏时的重载](../templates/author-kit/README.md#开发中替换托管代码)共用文件监听和构建步骤。 Creator 的 `riz dev --once` 已在同版隔离游戏中验证代码替换、旧 DLL 备份、相同 DLL 跳过、原版设置读回和本地曲卡重建。详见[验证记录](validation/steam-27110683-creator-reload-20261221/)。离线模式忽略游戏路径，修改清单会结束监听。要在独立进程运行可信项目并查看两局模拟结算，使用 `riz dev TimingDemo --offline --preview --once`。详见[预览两次结算](../templates/author-kit/README.md#预览两次结算)。

制作自制谱可直接阅读[三难度曲包教程](../templates/author-kit/README.md#用自己的音乐制作三难度曲包)。`riz new my-song --template song --charts easy,hard,insane --audio "D:\Music\demo.ogg"` 生成可编辑的曲目目录。谱师只需修改清单和素材，使用 `riz pack my-song` 生成单曲 ZIP。

第一次开发建议先完成[原版 Fast/Late 结算教程](../templates/author-kit/README.md)，使用 `riz new`、`riz check` 和 `riz pack`。成品 ZIP 可通过 [Player](Player.md) 导入。下方保留底层脚本用法，适合已有工程。

用 [`riz doctor --package`](../templates/author-kit/README.md#交付前检查包) 可离线检查模组、单曲和主题 ZIP。加 `--json` 可获取包类型、ID、SHA-256 和拒绝原因。命令不执行模组代码，已安装的依赖与冲突由 Player 在导入时核对。

解压 `RizToolbox-Creator-1.8.0-Steam27110683.zip`，安装 .NET SDK 8 和 PowerShell 7.2 或更高版本。进入解压目录，执行下列命令即可得到一个读取场景的独立插件。

```powershell
./New-RizMod.ps1 -Project ./WikiHello -Id wiki.hello
```

修改生成的 `Plugin.cs` 后，运行 `./New-RizMod.ps1 -Project ./WikiHello` 重新打包。输出在 `WikiHello/bin/packages`。关闭游戏后为命令添加 `-GameDirectory $game` 可首次部署，已有同名目录会被保留。打包和部署均无需完整仓库。

查找服务时，打开作者包里的 `sdk/API.md`。在作者包根目录运行以下命令检查清单中的 SDK 版本及必需能力。这个步骤不需要游戏和宿主。

```powershell
$r = ./Get-RizCapabilities.ps1 -SdkDirectory ./sdk -PluginManifest ./WikiHello/plugin.json
$r.plugin.sdkInRange
$r.plugin.required | Format-Table id, state, usage
$r.capabilities | Where-Object area -eq '游玩' | Format-List id, example, limit
```

`Declared` 只说明 SDK 声明了服务。预留 ID 标为 `Reserved`，未知 ID 标为 `Missing`。进入目标场景后再用 `-GameDirectory` 或 `-StatusPath` 查看提供者及操作状态。

13 个独立示例位于 `samples`。例如 `./New-RizMod.ps1 -Project ./samples/LiveInfo` 可以编译局内信息面板。使用 `-Template riz-song` 新建本地曲包时，普通预览包只支持登记、浏览和选谱。能力查询和热重载步骤见[作者包说明](../templates/author-kit/README.md)。

## 从源码仓库构建

需要 .NET SDK 8、PowerShell 7.2+。先在此仓库根目录构建引用包并安装本地模板：

```powershell
pwsh -File ./scripts/Pack-Sdk.ps1
dotnet new install ./templates/riz-plugin
dotnet new riz-plugin --name WikiHello --PluginId wiki.hello --output ./artifacts/WikiHello
dotnet restore ./artifacts/WikiHello/WikiHello.csproj --source ./artifacts/sdk --source https://api.nuget.org/v3/index.json
dotnet build ./artifacts/WikiHello/WikiHello.csproj -c Release --no-restore
```

模板面向 `net6.0`，通过 `IncludeAssets="compile"`、`PrivateAssets="all"` 引用 SDK。NuGet 从 `ref/net6.0` 选编译资产，该目录不提供运行时资产；这是 [NuGet 的资产选择规则](https://learn.microsoft.com/en-us/nuget/create-packages/select-assemblies-referenced-by-projects)。本项目的检查还直接验证 `project.assets.json`、生成 DLL 的引用身份和输出目录，防止把引用包误作运行时组件。

普通开发还原可使用本地 feed 与 NuGet；仓库的 `Test-SdkDistribution.ps1` 额外使用来源映射，确保 `RizToolbox.Sdk` 来自本轮本地包，并为每轮创建全新的包缓存。它不修改全局已安装模板。

## 放入游戏与启用

游戏关闭时，把以下两个文件复制到新目录 `BepInEx/RizToolbox/mods/wiki.hello/`：

```text
artifacts/WikiHello/bin/Release/net6.0/WikiHello.dll
artifacts/WikiHello/plugin.json
```

模板只读取当前场景并观察后续场景变化。运行中面板和游玩控制不是它的职责。入口类的 `Manifest` 和 `plugin.json` 必须同时更新 ID、版本、SDK 范围及依赖，入口构造函数不进行游戏操作。

重启游戏后，已有安装的启用选择会保留。要从作者包目录启用插件，可以在游戏运行时提交命令并等待激活结果。

```powershell
$r = ./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId wiki.hello -WaitSeconds 30 -AwaitActivation
$r | Format-List Succeeded, Outcome, Receipt
```

在 `status.json` 查看插件状态及不可用原因。宿主会在停用时清理回调，再次启用须重新取得服务。

插件启动所需的服务应列进 `requiredCapabilities`。普通运行模式下，部分模块只在插件请求后建立，单独调用 `GetService` 不会唤醒模块。等待能力就绪的插件仍会提出需求。参见[运行模式与发行包](Runtime-modes.md)。

## 选择接口和版本

程序集身份固定为 `RizToolbox.Sdk, Version=1.0.0.0`，契约版本为 `SdkInfo.Version == 1.8.0`。插件清单包含最小兼容 SDK 与排他的上限；运行时还须按能力 ID 查询服务及细分操作。引用 SDK 里的接口不代表当前游戏构建提供相应服务。

`artifacts/sdk/sdk-contracts.json` 由当前 SDK 引用程序集与版本能力目录生成，列出服务、条件、已声明的操作和接口。实际运行状态请另查宿主。实际支持与验收范围见 [开发清单](ROADMAP-0.4.md)。接口用法见 [SDK](SDK.md)，原生时钟、控制、UI、资源与内容均有各自限制。

`OperationResult` / `OperationResult<T>` 和已有的 `Result` / `Result<T>` 都以 `OperationError` 表示失败。服务视图在作用域失效或错误线程访问时返回 `ScopeExpired` / `WrongThread`，携带所请求能力，并在已知目标时保留目标 ID；拒绝分支不会调用后端。`GetService<T>` 的失败字段是 `Error`，无需解析文本原因。返回普通列表或原始值的方法仍可能抛失效异常。完整工厂与代码目录见 [操作错误](Operation-errors.md)。

## 验证分发与可重复打包

```powershell
pwsh -File ./scripts/Test-SdkDistribution.ps1
```

该脚本保留生成源码、还原锁文件和结果于新的 `artifacts/sdk-distribution-<ID>/`，不会启动游戏。完整构建也执行此检查。`Pack-Sdk.ps1` 对 SDK 8 生成的未签名 NuGet 包统一 ZIP 时间、OPC 属性路径和关系 ID；DLL 内容不变，拒绝处理已有签名的包。相同引用输入的两次全新 pack 已验证哈希一致，见 [复打包证据](validation/distribution-sdk-20261020/repack-reproducibility.json)。

统一编译启用确定性输出及源码路径映射；不同 SDK、依赖或源码仍可能产生不同结果。相同输入复打包不代表已证明任意机器上的完整游戏包可复现，干净宿主构建和升级矩阵仍需独立验收。
