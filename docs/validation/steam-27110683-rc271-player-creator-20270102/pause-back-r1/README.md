# RC271 CLI Pause/Back 验收

日期：2027-01-02（UTC+8）

这是当前分支在 Steam 27110683 隔离 Unity 副本中的命令行验收。使用
`Test-LocalCatalog.ps1 -RunSong -ResultAction PauseBack -IsolatedDesktop`，未操作
Steam 安装目录或真实游戏界面。

## 结果

- LOCAL 曲目 `sample.local-library:tide-signal` 的 Easy 谱成功进入游玩。
- 命令顺序为 `Pause`、`Back`。两次请求都绑定同一 run
  `4182286d12624748b72153b36eb86671`，控制分发最大间隔记录为 0 ms。
- `Back` 通过原版暂停菜单路径结束本局，结果为 `Skipped=true`、`endReason=Skipped`，
  随后回到 `LevelList`。
- 本地结果窗口声明 1 次，已退休。没有调用原版成绩结果，471 条官方成绩摘要保持不变，
  SHA-256 为 `ACE3758C00362B2EB5D5DA96F09BCB374E09D2B4C8C00402908518864096394B`。
- `returnToVerifiedList` 延迟为 10608.17 ms，最终 `returnToListScene` 为 1745.54 ms，
  期间包含异步退休等待。原始过程摘录见 [`flow.md`](flow.md)。

## 边界

这条证据证明了隔离副本中的暂停菜单返回和本地会话退休。它没有覆盖真实 Steam UI、
手柄输入、长时间游玩、音画同步或整体稳态卡顿。日志里的分配和阶段耗时只用于定位，
不能单独推出内存泄漏或无卡顿结论。

