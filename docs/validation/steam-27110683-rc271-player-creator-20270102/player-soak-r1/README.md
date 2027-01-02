# RC271 Player 轻量启停与稳态基线

日期：2027-01-02（UTC）

这是当前 Player 包在 Steam 27110683 隔离 Unity 副本中的轻量 soak。使用
`Test-FrameworkSoak.ps1 -Scenario Player -Cycles 1 -SteadySeconds 10`，没有启动
Steam 安装目录，也没有操作真实游戏界面。

## 结果

- Player 默认组合、全量随包模组和空组合都完成 10 秒稳态窗口。
- 三个窗口都记录 0 个不少于 50ms 的更新间隔。最大全量窗口 P99 为 0.2558ms，
  峰值为 4.939ms。默认组合 P99 为 0.1479ms，空组合 P99 为 0.0916ms。
- 1 轮逐模组停用和重新启用完成。每个停用阶段的 `Scopes`、
  `RetainedOwnedResources` 和 `CachedServiceViews` 都回到 0。
- 隔离进程以退出码 0 结束，Player 模式和模组清单保持有效。

## 边界

这是一轮隔离的启停与计数基线。它不能证明长时间运行没有泄漏，也不能替代真实 Steam
UI、音画同步、手柄和长时间换曲验收。日志中的分配量用于定位，不能单独推出性能承诺。

详细测量见同目录的 `measurements.ndjson` 对应临时输出
`D:\\riz-m2\\rc271\\player-soak-20270102-r1`。

