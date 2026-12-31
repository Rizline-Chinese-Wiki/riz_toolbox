# RC266 · 从第一份模组到连续换曲

Steam 27110683 · Windows x64 · Player 0.4.0 LOCAL · Creator 1.8.0 · 2026-12-31

本批沿用 [RC265 的 Player](../steam-27110683-lean-judgements-20261231/)，更新作者指南、打包方式和验收工具。独立重建的 Creator 含 165 个文件，入口与五篇指南发生变化。其余 159 个文件与前版逐字节相同。[完整版本、散列与采样结果](results.json)

## 从零制作结算模组

在带中文和空格的目录解压 Creator，按[首页教程](../../../templates/author-kit/README.md)创建 `wiki.timing`。项目只引用公开 SDK 1.8.0。把 Fast / Late 改为偏早 / 偏晚，离线预览同时检查普通和本地结算。第一局显示偏早 3、偏晚 1，第二局显示无判定数据。数字来自模拟输入。

把只含 DLL 和 plugin.json 的 ZIP 交给 Player 导入，核对两份文件与包内原件相同。两个独立的隔离游戏进程都从同一包开始，各完成一局、结算重试、再完成一局、返回选曲，最后退出并卸载。

| 游戏环境 | 实际观察 |
| --- | --- |
| 普通玩家 | 9 个随包模组、教程模组及验收探针同时生效。两次进入原版结算，未使用开发面板读取内部状态。 |
| 开发模式 | 结算区域两次各挂载 1 行，返回以后为 0 行。区域归属均为 `wiki.timing/timing`，未报告回调失败。 |

两轮都在退出后核对并执行移除请求，恢复原来的配置和 9 个随包模组。471 条官方成绩摘要前后相同。脚本核对了行数和归属，排版、真实偏差单位和音画同步仍需人工验收。

## 同一进程交替游玩

使用 [Test-LocalCatalog.ps1](../../../scripts/diagnostics/Test-LocalCatalog.ps1) 在隔离副本中实测。长谱 11 局，每局 14 个音符。短谱 10 局，每局 1 个音符。全部自然放过，逐局核对漏击、零分、本地成绩卡和选曲返回。

共 21 个独立局次、20 次换曲，21 次经过原版 `LevelOverControl.SetDetails`。官方成绩结算调用为 0，471 条成绩摘要前后相同。进程正常退出，原配置已恢复，额外谱面和探针已移除。

在仓库目录执行下列脚本时，`$game` 指向已导入 Tide Signal 的隔离测试副本，`$kit` 为解压的匹配版 Creator，`$zip` 为该 Player 的 player.zip。`$out` 和 `$restore` 分别指定新的输出目录和独立还原目录。

```powershell
$run = @{
    IsolatedGameDirectory = $game
    Out = $out
    KitDirectory = $kit
    RestoreDirectory = $restore
    StandardPlayerZip = $zip
    IsolatedDesktop = $true
    RunSong = $true
    StartupTimeoutSeconds = 480
    ResultAction = 'Return'
    SongCycles = 21
    TestScoreCard = $true
    TestResultPage = $true
    TestResultMusic = $true
    TestResultExit = $true
}
./scripts/diagnostics/Test-LocalCatalog.ps1 @run
```

| 观察区间 | 中位数 | P95 |
| --- | ---: | ---: |
| 发出请求至受理 | 1.56 s | 1.78 s |
| 返回至进入选曲场景 | 2.51 s | 2.76 s |
| 返回至验收脚本完成曲卡核对 | 10.20 s | 10.60 s |

P95 取有序样本中第 20 项。受理后还有入场与倒计时。曲卡核对还包含探针等待。以上区间均不能代替玩家从点击到音符移动的计时。

## 资源与回归

在第 3 和第 19 局回到同一首长谱时，随包模组和临时探针的作用域、持有资源、服务视图计数逐项一致。进程私有内存增加 102.98 MiB，托管内存增加 23.65 MiB，句柄增加 27。单次长测无法确定增长来源，也不能证明长时间稳定。

安装器的 47 项通用检查集中到 Player 组。对照原有断言，Player 91 项、开发面板 18 项、模组目录 45 项全部通过，少执行 94 次重复检查。离线脚本覆盖 83 项诊断及报告校验。

Creator 的连续保存预览首次在第二次编译期间超出 120 秒。沿用同一套件和原超时，从预览监听步骤重跑。确认丢弃草稿、发布最后一次修改、编译失败后可继续编辑。未把分段复验记为单次全程通过。
