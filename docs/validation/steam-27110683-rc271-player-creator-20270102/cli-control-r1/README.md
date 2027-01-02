# RC271 CLI 实机流程补充

日期：2027-01-02（UTC+8）

这是隔离 Unity 游戏副本的命令行验收，使用当前分支的 `Test-LocalCatalog.ps1`、`Send-HostCommand.ps1` 和前台隔离桌面。未操作 Steam 安装目录。

## 结果

- 启动并注册本地曲目 `sample.local-library:tide-signal`，EASY。
- 原版结果页面入口为 `LevelOverControl.SetDetails`，结果页声明 2 次，退休 2 次。
- 暂停、继续、暂停、重试四步均完成。控制分发最大间隔 37.041 ms，没有超过 50 ms 的停顿。
- 重试后新一轮 `RunGeneration=3` 正常进入并完成，随后返回 `LevelList`。
- 结果音乐两页均出现，淡出 78/94 ms。返回期间曾短暂等待异步消费者退休，随后状态清除并完成返回。
- 官方成绩摘要 471 条保持原 SHA，未写入官方成绩。
- 进程自然退出，命令返回码 0。

## 边界

这次是隔离副本和命令行控制证据，前台保持由测试桌面提供。`song.log` 和 `trace.log` 记录流程事件，`latest.json` 只是最终状态快照，不单独承担流程结论。日志中的聚合 tick 样本仍有超过 1 ms 的记录，因此这次不能据此宣称完全没有卡顿。它验证了控制和结果链路，不能替代普通 Steam Player 的鼠标、手柄、长时间游玩及失焦恢复验收。
