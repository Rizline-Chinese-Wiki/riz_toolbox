# Creator 在选曲页热重载

2026-12-21，Steam 27110683，SDK 1.8.0。使用 [同一批 Player 与 Creator](../steam-27110683-player-creator-alignment-20261221/)，在两个独立桌面的临时游戏副本会话里测试。未操作实际 Steam 安装。完整指纹、命令结果和回调次序见 [result.json](result.json)。

## 作者操作

两次均由解压后的 Creator 执行 `new`、`install`、`pack` 和 `dev --once`。测试项目只引用公开 SDK。先验证宿主拒绝直接重载运行中的模组，再由 Creator 自动停用、备份、替换、重载和重新启用。每次都在同一进程、同一个选曲页完成。

- 安装的第二版 DLL 与独立打包的 ZIP 内文件逐字节一致。备份与第一版相符，清单未改变。再执行一次得到 `No DLL change.`。每版只有一次启用记录。
- **原版设置**。只打开一次设置页。两个版本分别读到四项音量设置及可用的覆盖入口，使用不同的服务实例。本次没有改动用户音量。
- **本地谱**。测试模组使用与模组管理页相同的 `ILocalSongBrowser.ShowChart`。两个版本都先核对错误修订号被拒绝，再定位安装器导入的 Tide Signal EASY。两次均创建原版曲包入口、选中目标、打开含收藏标签的曲目列表并释放选择。两次停用浏览器后，宿主记录的作用域、保留资源和服务引用均归零。没有发起游玩。
- 两个进程均正常退出。临时模组已移出，启用文件恢复到原哈希。两次都观察到资源已释放的 Unity 告警，设置页 168 条，曲卡 167 条。告警也会在没有本地谱游玩的流程中出现，尚不能据此判断归因。

## 复现

在安装同版 Player 的隔离副本里使用 Creator 开启开发模式，关闭验证插件。第二条命令还需安装本地曲库、浏览器并导入 Creator 自带的 Tide Signal。每个输出目录须未被占用。

```powershell
$test = @{ IsolatedGameDirectory=$game; KitDirectory=$kit; UseCreator=$true }
./scripts/diagnostics/Test-ManagedReload.ps1 @test -OpenSettings -Out "$work/settings"
./scripts/diagnostics/Test-ManagedReload.ps1 @test -ShowLocalChart -Out "$work/local"
```

实测覆盖命令、原版控件和服务生命周期。尚未验证视觉布局、实体鼠标与手柄、F10 面板操作、持久监听期间的编辑器保存行为。上面的曲卡验证没有借用模拟输入或替代 UI。
