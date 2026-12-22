# 用保存的诊断记录验证 Creator 事件回放

适用 Windows x64、Steam 27110683、RizToolbox 0.4.0 和 SDK 1.8.0。使用本次生成后重新解压的 Creator ZIP，核对 SDK 指纹、运行时和 13 个示例的配对信息。Player 和游戏进程没有改动。文件摘要与测试计数见 [results.json](results.json)。

## 复现

按 [Creator 教程](../../../templates/author-kit/README.md#用游戏记录回放一次重试)先创建 TimingDemo。选择一次已结束的游玩会话，该目录应包含 `session.json` 和从 `events-000001.jsonl` 开始的事件文件。

```powershell
$session = 'D:\Rizline\BepInEx\RizToolbox\diagnostics\会话目录名'
.\riz.cmd dev .\TimingDemo --offline --preview --once --replay $session
.\riz.cmd dev .\out\studio.signal-1.0.0-be789.zip --offline --from $bep --with .\Companion --replay $session
```

在仓库中运行 [Test-CreatorObservers.ps1](../../../scripts/diagnostics/Test-CreatorObservers.ps1) 时会生成开发包和独立 SDK 模组，并调用 [Test-CreatorReplay.ps1](../../../scripts/diagnostics/Test-CreatorReplay.ps1)。这部分测试生成两段临时日志，无需用户提交游玩记录。

## 验证结果

- 使用此前《Tide Signal》EASY 的本地重试记录。6 次切场景、2 次开局、2 次结算均按原顺序分发。SDK 项目和 be.789 插件 ZIP 收到同一对局次，第二次开局使用新编号，每个模组每局仅收到一次开局与结算。
- 两局均为 0 分，实际记录的 Fast 和 Late 都是 0。TimingDemo 的结算文字与本地摘要分别展示了两局的原值。经过显式授权的 C++ 示例在两局分别算出距目标 750000 分。默认两局模拟路径仍可单独运行。
- 合成用例共 14 项检查，涵盖分卷、重试、缺失谱面 ID、失败结算、Fast 5 / Late 3 及缺失判定统计。混入不同会话、重复局次、关联冲突、记录不完整、场景代数矛盾或跳号、结算原因冲突和错误版本时，回放在加载插件前停止。游戏目录没有被创建，原始日志、输入 ZIP 保持不变。

## 范围

事件来自已记录的 `GameSceneChanged`、`RunStarted` 和 `RunFinished`。日志中的其他文本不交给插件。回放按原顺序执行，不模拟帧间隔、输入或 Unity 界面。未观察到的字段保持缺失。实机记录是输入，这项测试没有启动游戏，也不能代替真人偏差统计、Unity 绑定或第三方代码的实机准入。
