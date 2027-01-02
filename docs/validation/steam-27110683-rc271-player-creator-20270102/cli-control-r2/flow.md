# CLI 控制流程

## 命令

```powershell
pwsh -NoProfile -File scripts/diagnostics/Test-LocalCatalog.ps1 `
  -IsolatedGameDirectory D:\\riz-m2\\local-27110683-1216\\fresh-standard-r40\\game `
  -Out D:\\riz-m2\\rc271\\cli-live-20270102-r8-current `
  -KitDirectory D:\\riz-m2\\rc271\\generated-author-r2\\kit `
  -StandardPlayerZip D:\\riz-m2\\rc271\\delivery\\player-LOCAL\\player.zip `
  -RunSong -TestPauseRetry -ResultAction RetryAndReturn `
  -IsolatedDesktop -StartupTimeoutSeconds 180
```

## 观察

1. CLI 选择并启动 Tide Signal Easy。
2. 同一 run 依次接受 Pause、Resume、Pause 和 Retry。
3. Retry 通过原版 Retry 回调产生新的 run，随后自然结算。
4. 结果页通过原版 `LevelOverControl.SetDetails` 观察到两次。
5. Return 完成后场景回到 `LevelList`，Player 进程自然退出。

