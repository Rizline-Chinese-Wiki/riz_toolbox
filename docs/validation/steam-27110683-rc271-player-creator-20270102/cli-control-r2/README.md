# RC271 CLI 控制回归 r2

日期：2027-01-02（UTC+8）

这是当前 Player 包在隔离 Unity 副本上的命令行控制回归。测试通过
`Test-LocalCatalog.ps1` 调用公开的 Player 控制链路，没有操作 Steam 安装目录，也没有使用
桌面窗口点击。

## 结果

- 曲目：`sample.local-library:tide-signal`，Easy。
- 控制顺序：`Pause → Resume → Pause → Retry → Return`。
- Pause、Resume、Retry 都绑定到当前 run 和 controller generation。
- Retry 使用原版 `NormalModeInLevelController.Retry` / `StartCoroutine_Auto`，随后进入新的
  `RunGeneration=3`。
- 两次结果页均来自原版 `LevelOverControl.SetDetails`，共 2 次声明和 2 次退休，最后返回
  `LevelList`。
- 控制记录的最大间隔为 30.8097 ms，超过 50 ms 的间隔为 0。
- Retry 到再次进入游玩的观测时间为 8457.74 ms，Pause 链路重试到进入游玩的观测时间为
  7369.8 ms。
- 官方成绩摘要 SHA-256 保持
  `BD546AE8B13228D5FCF42F82BBB7BE1FB28969C5748F68A800C003E435F222FC`，没有写入官方成绩。
- 进程自然退出，退出码为 0。

机器结果 `catalog.json` 的 SHA-256 为
`F1E5741F98372F9F2697F1A60ACF9C0C601DB4676EB067D19C6987206588ABE3`。

## 边界

这项证据覆盖 CLI 控制、LOCAL 结果和返回链路。它仍然是隔离副本测试，不能替代真实 Steam
Player 的鼠标、手柄、真人键盘、长时间游玩、失焦恢复和音画同步验收。

