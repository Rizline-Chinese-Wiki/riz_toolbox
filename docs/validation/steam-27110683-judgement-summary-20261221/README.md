# 上局判定与随包更新

Steam 27110683 隔离副本，Player 0.4.0，SDK 1.8.0。游戏运行时沿用 [#234](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/234) 的同一组组件。两份安装载荷均由本次 Creator 的独立模组 ZIP 生成。文件摘要、局次、成绩校验和日志摘录见 [results.json](results.json)。

## 作者和玩家包

- Release 解决方案零警告、零错误。基础模组 21/21，UI 与输入 168/168。Creator 独立编译 13 个示例，通过同批次校验和 7 种文件不匹配拒绝测试。
- 用解压后的 TimingReport 和 JudgementAnalysis 两个真实模组包运行 `RizToolbox.UiInput.Tests --creator-result-packages`。模拟原版控件验证 20 轮结算、持久化开关、关日志回看、重试、跨会话与迟到回调、四档边界、未校准值、弹窗打开时停用和重启清空。未读到结算时只显示标明来源的采样值。
- 常规版安装验证 87 项，本地游玩版 96 项。两个 EXE 通过两种窗口布局的 `--self-test`。首次使用全正斜线的自定义解压路径启动 LOCAL 时，在自检写目录前报 0xc00000fd。同一文件按 Windows 路径重试通过，也在未指定专用解压路径时通过 `--verify`。

## 游戏复核

1. 备份旧隔离环境的 239 个文件。用安装器升级，226 个受管文件逐一复核，只有 JudgementAnalysis 的 DLL 和清单改变。原有四个曲目文件保持原样。
2. 用 `Test-LocalCatalog.ps1 -StandardPlayerZip … -IsolatedDesktop -RunSong -ResultAction RetryAndReturn` 运行已有的 Tide Signal EASY。九个随包模组与独立 SDK 测试模组同局启用。两次开局分别观察到暂停、继续和各自的判定报告，返回选曲后正常退出。原版结算调用为 0，471 条原版成绩摘要未变。临时模组已撤回，开关文件与受管文件复核通过。
3. 两局都是单音符 Miss。没有真人偏差样本。当前适配器报告 `RawGameUnits`，没有据此换算毫秒。原版设置入口在选曲列表加载时两次报告尚未就绪。本次没有在实机点击该按钮。实际布局和手柄操作仍需核对。

此次重试到第二次游玩约 9.87 秒，返回选曲场景约 3.31 秒。Unity 日志仍有 4 条 CutOut 未激活、1 条 Event System 和 167 条资源重复释放提示，未认定来源。
