# RizToolbox

RizToolbox 是《律动轨迹》Steam 版的模组平台。玩家安装一套运行时，作者用公开 SDK 扩展原版界面和游戏流程。

**开发预览 · Windows x64 · Steam 27110683 · 框架 0.4.0 · SDK 1.8.0**

从 [GitHub Actions](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/actions/workflows/build.yml) 选择 main 上成功的同一次构建。支持范围与待验证项集中在[开发清单](docs/ROADMAP-0.4.md)。

| 下载 | 用途 |
| --- | --- |
| **Player** · `RizToolbox.exe` | 退出游戏后双击，确认游戏目录，勾选需要的模组并安装。之后从 Steam 启动。 |
| **Creator** · `RizToolbox-Creator-1.8.0-Steam27110683.zip` | 解压后使用模板、SDK、示例和开发命令。游戏使用 Player 安装的运行时。 |

## 玩家

Player 可查找 Steam 库、核对游戏版本、保存模组开关、导入 ZIP、更新、修复和卸载。无需另装 Python、PowerShell 或 .NET SDK。其他构建产物供维护和独立开发使用。

- **安装或更新模组**　退出游戏，在 Player 点「导入 ZIP」。更新已导入的模组时，选择同一 ID 的更高版本，原来的开关会保留。模组与游戏在同一进程中运行，只安装可信的代码。
- **处理模组异常**　游戏内打开「设置 → 模组 → 关于与诊断 → 异常与等待」。有「确认管理」提示时可直接打开对应模组的菜单。缺少依赖时，先退出游戏并导入所需模组。
- **游玩本地谱**　确认安装器标题中有「本地游玩」。用「导入 ZIP」添加单曲，进游戏后选择「开始 → 本地谱」。GitHub Actions 的「本地谱仅浏览」版支持导入和浏览。两个版本都会保留同名曲目。
- **已有 BepInEx**　检测到匹配的 be.789 后可选择备份并迁移。旧插件与配置留在原处，此预览暂不加载它们。卸载时恢复原启动文件。

详见 [Player 安装和恢复](docs/Player.md) 与[更新模组和本地谱实测](docs/validation/steam-27110683-player-managed-updates-20261230/)。

## 作者

安装 .NET SDK 8 和 PowerShell 7.2 或更高版本，在 Creator 解压目录执行以下命令，生成一个在原版结算页显示 Fast / Late 的模组。

```powershell
.\riz.cmd new TimingDemo --template timing --id wiki.timing
.\riz.cmd check TimingDemo
.\riz.cmd pack TimingDemo
```

将 `TimingDemo/bin/packages` 中的 ZIP 交给 Player 导入。模组只引用公开 SDK。能力可用性由游戏版本、当前场景及已启用的服务决定。

[首个模组与无代码单曲](templates/author-kit/README.md) · [SDK 入门](docs/Authoring.md) · [服务与生命周期](docs/SDK.md) · [原版界面与输入](docs/Ui-input-navigation.md) · [资源替换](docs/Visual-resources.md) · [开发与贡献](CONTRIBUTING.md)

## 从源码构建（开发者）

### 环境要求

| 场景 | 需要安装 |
| --- | --- |
| 只编译托管代码（C#） | Windows 10/11 x64、[.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)、PowerShell 7.2+（`pwsh`） |
| 编译原生组件（C++/MASM） | Visual Studio 2019 或 2022（勾选「使用 C++ 的桌面开发」，含 MSVC x64 与 Windows 10 SDK） |
| 跑全量离线回归 | Python 3.8+，并执行 `python -m pip install capstone pefile` |

### 常用命令

```powershell
dotnet build .\RizToolbox.sln -c Release
.\scripts\Build.ps1 -Steam27110683Profile -PackageKind Runtime,Basic,Author -SkipTests
```

上述命令生成内部组件。组装 Player、Creator 和运行安装测试的完整步骤见[构建验证](docs/validation/steam-27110683-platform-20261219/)。仓库与发行包均不含游戏文件。

### 仓库目录

```text
src/
  RizToolbox.Sdk/        插件编译期公共接口、DTO 与错误类型
  RizToolbox.Core/       插件依赖管理、启停、作用域、冲突协调与日志
  RizToolbox.Hosting/    plugin.json 校验与独立插件包隔离加载
  RizToolbox.Runtime/    IL2CPP 导出封装、原生入口与 Unity 调用桥
  RizToolbox.Adapter/    Rizline 具体版本适配与各项游戏服务
  RizToolbox.Loader/     Doorstop 启动入口、宿主主循环与命令处理
native/                  Doorstop 补丁、原生运行核与底层测试夹具
plugins/                 随包分发的内置功能插件（如 BackgroundPlay）
examples/                示例插件与基础插件包源码
templates/               插件模板（riz-plugin）、曲包模板（riz-song）与作者包入口
packaging/               SDK NuGet 打包说明
tools/                   Player 安装器、Creator 命令与曲包工具
scripts/                 构建、打包、安装、卸载与验证脚本
tests/                   托管回归、包隔离与游戏状态测试
docs/                    使用与开发文档（docs/validation/ 为历史验收证据）
.docs/                   历史设计与验证资料
```
