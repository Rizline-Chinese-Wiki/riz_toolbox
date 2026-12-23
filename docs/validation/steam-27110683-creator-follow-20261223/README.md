# Creator 在游戏进程外观察实际游玩

Windows x64，Steam 27110683，Player 0.4.0 LOCAL，Creator / SDK 1.8.0。测试使用已有的隔离副本和本次 ZIP 解压出的 Creator，保留 Standard 模式。文件指纹、观察计数和耗时见 [results.json](results.json)。

## 复测

1. 按 [Creator 的观察插件示例](../../../templates/author-kit/README.md#离线调试-bepinex-插件)打包观察插件。先核对归档及 be.789 运行库，确保代码可信。
2. 使用仓库的 [本地曲库实测脚本](../../../scripts/diagnostics/Test-LocalCatalog.ps1)，选择隔离桌面、同指纹 LOCAL Player ZIP、`RetryAndReturn` 和练习暂停。游戏以正常玩家模式运行。脚本加载的本地场景测试模组负责驱动游玩，和被观察的外部插件分开。
3. 在另一个终端，确认隔离游戏已生成新的 `status.json` 后执行以下命令。手动操作时可在主菜单启动观察，随后开局一张本地谱，重试一次并返回选曲。

```powershell
.\riz.cmd dev $zip --follow $game --from $bep
```

4. 游戏退出后对同一会话执行 `riz dev TimingDemo --offline --preview --once --replay <会话目录>`，对照局次编号和结算数据。记录中有个人路径和局次 ID，不随仓库分发。

## 结果

- 标准玩家模式中的九个随包模组和本地测试模组均正常。独立 Creator 进程使用固定版本 be.789 加载三个示例及作者的 `creator.signal`。作者插件没有装进游戏。
- 游戏尚在运行时已读到开局、第一次结算和本地重试。总计 6 次场景切换、2 次开局、2 次结算，两个不同的局次编号均与原始记录逐一对应。无漏发、重复或跨局关联。两局都由练习工具触发暂停，核对游玩 HUD、暂停菜单、本地结算标签和返回时的清理。
- 独立结算接收两次，原版结算调用 0 次，471 条官方成绩保持不变。游戏和监听进程均正常退出。临时模组已移除，核对 226 个安装文件、启动配置、启停记录和测试曲目的四份源文件。
- 两局均无真人打击。TimingDemo 离线回放分别在两种结算文字里显示了原始的 Fast 0、Late 0。结果页重试到重新运行用时 9568.01 ms，仍需改善。没有用该时间推断监听开销。
- [保存会话测试](../../../scripts/diagnostics/Test-CreatorReplay.ps1)通过 14 项检查。[在线读取测试](../../../scripts/diagnostics/Test-CreatorFollow.ps1)通过 6 项检查，使用具有相同文件共享方式的临时写入端，覆盖普通与开发模式、中文字符分次写入、日志轮换、关闭后读完末尾、拒绝过期状态和混入其他会话。

观察依赖已有日志，只读当前会话，不能覆盖逐帧信息或 Unity 交互。该验证没有把一般第三方插件或原生库载入游戏。
