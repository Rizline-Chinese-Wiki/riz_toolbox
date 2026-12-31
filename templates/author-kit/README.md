# RizToolbox Creator 1.8.0

给 Steam 27110683 的 Player 0.4.0 制作模组。玩家只需 Player。作者在 Windows x64 上安装 [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0) 和 PowerShell 7.2 或更高版本，解压 Creator 后在 `riz.cmd` 所在的目录打开终端。首次还原 .NET 6 目标包可能需要联网。

**想做自制谱或主题？** 直接从[导入示例曲](guides/Content.md#直接放入自制谱)、[制作多难度曲包](guides/Content.md#用自己的音乐制作三难度曲包)或[制作主题](guides/Content.md#不写代码制作主题)开始，这三项都不用写 C#。

## 第一个模组 · 在原版结算页显示 Fast / Late

### 1. 新建并预览

```powershell
.\riz.cmd new TimingDemo --template timing --id wiki.timing
.\riz.cmd dev TimingDemo --offline --preview --once
```

预览会执行模组代码，请只运行可信项目。它模拟两局，游戏可以保持关闭。第一局应该显示 `Fast 3    Late 1`，第二局应该显示「本局未采集到判定数据」。如果第二局还在显示第一局的数字，请检查自己是否缓存了上局数据。

### 2. 改一行再试

打开 `TimingDemo/Plugin.cs`。试试把 `Fast` 和 `Late` 改成「偏早」和「偏晚」，保存后再执行一次预览命令。

```csharp
using RizToolbox.Sdk;

namespace TimingDemo;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        ctx.Results.AddSection("timing", result =>
            result.Timing is { } t ? $"Fast {t.Fast}    Late {t.Late}" : "本局未采集到判定数据"
        ).OrThrow();
    }
}
```

宿主会在重试时切换局次，在停用时移除结算行。项目只引用公开 SDK。模组 ID 和所需能力都写在 `TimingDemo/plugin.json` 中。可以对照[示例源码](samples/TimingReport/Plugin.cs)和[清单](samples/TimingReport/plugin.json)。

### 3. 打包给玩家

```powershell
.\riz.cmd pack TimingDemo --output .\packages
```

将 `packages` 里的 ZIP 交给玩家，用 Player 导入。自己测试时先关闭游戏，把下面的路径换成实际安装目录。

```powershell
.\riz.cmd install TimingDemo --game 'D:\SteamLibrary\steamapps\common\Rizline'
```

启动游戏，启用 `wiki.timing` 并完成一局。普通曲目看原版结算页的重试按钮旁，本地谱看曲师名后。换曲后核对新一局的数据，再停用模组确认结算行消失。预览只检查回调与文字排版，实际布局要进游戏核对。

## 按任务查找

| 想做什么 | 从哪里开始 |
| --- | --- |
| 查 API、监听事件、加按钮或做 HUD | [SDK 与原版界面](guides/SDK.md) · [13 个独立项目](samples/) |
| 创建项目、验证 ZIP、部署、热重载 | [开发命令](guides/Development.md) |
| 制作曲包、主题或读取本地成绩 | [内容创作](guides/Content.md) |
| 看宿主状态、诊断依赖、分析一局日志 | [调试与排错](guides/Diagnostics.md) |
| 调试 be.789 观察插件、回放事件、调用 C++ 示例 | [进阶示例](guides/Advanced.md) |

在终端运行 `.\riz.cmd doctor --capability riz.gameplay.controls` 查看一项能力，解压包内的 `sdk/API.md` 列出全部接口和使用条件。
