# RC271 CLI Pause/Retry 验收

日期：2027-01-02（UTC）

这是当前分支在 Steam 27110683 隔离 Unity 副本中的标准 Player 命令行验收。使用
`Test-LocalCatalog.ps1 -RunSong -TestPauseRetry -ResultAction RetryAndReturn -StandardPlayerZip`
完成，未操作 Steam 安装目录或真实游戏界面。

## 结果

- 标准 LOCAL Player 成功加载 `sample.local-library:tide-signal` 的 Easy 谱。
- 首局完成后执行了 `Pause`、`Resume`、`Pause`、`Retry`。暂停到重试沿用原版
  `NormalModeInLevelController.Retry` 的 `StartCoroutine_Auto` 入口。
- 重试产生新的 run generation，并成功再次进入游玩。第二局自然完成后返回
  `LevelList`。
- 命令分发的最大间隔为 29.7811 ms，记录中没有超过 50 ms 的间隔。暂停、继续、
  再次暂停和重试的 dispatch 分别为 14.692 ms、38.31 ms、14.9233 ms、2.2774 ms。
- 结果页声明 2 次、退休 2 次、重试 1 次、返回 1 次。`originalResultCalls=0`，
  官方成绩摘要保持不变，471 条成绩的 SHA-256 为
  `BD546AE8B13228D5FCF42F82BBB7BE1FB28969C5748F68A800C003E435F222FC`。
- 重试后再次运行耗时 7937.48 ms，暂停后重试耗时 7885.2 ms，最终返回选曲页耗时
  2359.03 ms。

## 边界

这条证据证明了隔离标准 Player 中的 CLI 暂停、继续、重试、结果页回收和返回选曲流程。
它没有覆盖真实 Steam UI、手柄输入、长时间游玩、音画同步或整体稳态卡顿。日志里的
耗时用于回归定位，不能单独推出真实机器上的帧率结论。

