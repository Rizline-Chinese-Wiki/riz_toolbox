# CLI 流程摘录

原始 `song.log` 和 `trace.log` 保留在隔离验收目录。仓库只保存下面的可读摘要，避免把整份运行日志作为长期接口。

```text
05:45:27  LocalResultDisplayed surface=LevelOverControl.SetDetails RunGeneration=1 Miss=1
05:45:37  retry .../1
05:45:47  Pause prepare=5.3477ms dispatch=27.1104ms maxGap=0ms
05:45:49  Resume prepare=1.1228ms dispatch=28.2ms maxGap=0ms
05:45:52  Pause prepare=1.2371ms dispatch=14.396ms maxGap=37.041ms gapsOver50Ms=0
05:45:54  Retry prepare=1.3055ms dispatch=2.221ms
05:46:10  LocalResultDisplayed surface=LevelOverControl.SetDetails RunGeneration=3 Miss=1
05:46:20  return .../3
05:46:29  returned LevelList 9
05:46:29  finished matched after=471/40/39/ACE3758C00362B2EB5D5DA96F09BCB374E09D2B4C8C00402908518864096394B
```

返回过程中两次出现 `UnityEventConsumers=Pending` 和 `AsyncConsumers=Pending`，分别在后续退休日志中清除。这个等待属于本次流程的已观察行为，不能把返回延迟写成零等待。

`latest.json` 是最终状态快照，`focus.json` 记录前台状态，`commands.ndjson` 记录命令回执。聚合 tick 仍存在超过 1 ms 的样本，本摘要只对命令分发间隔作结论，不宣称整体无卡顿。
