# Steam 27110683 RC271 Player / Creator 离线验收

日期为 2027-01-02。对象是提交 `19a691e1f01e0fea85ec120a88347e205a74bbfa` 生成的 RC271 LOCAL 包。

## 结论

Player、Creator、交付类型检查、隔离升级和带前台窗口守护的两轮连续本地曲目流程均通过。两轮都走通了开局、练习模组自动暂停后用原版 Resume 恢复、原版结算页、返回选曲、资源快照和成绩摘要保持。此前不带前台守护的 CLI 运行在第二轮失去窗口焦点，触发原版 `Application.isFocused=false` 暂停分支，已确认为测试启动夹具缺口，保留原失败日志，不把它当作产品失败。因此本次为 **RC 离线验收通过**，真实 Steam UI 和正式发布前的版本升级路径仍未验收。

本轮只使用 `D:\riz-m2\local-27110683-1216\fresh-standard-r40\game` 隔离副本和 CLI 探针，没有安装或启动 Steam 中的 Rizline，也没有操作真实游戏 UI。

## 已通过

| 范围 | 结果 |
| --- | --- |
| Player 全新安装 | 109 项。226 个归属文件、9 个随包模组、备份/修复、卸载保留用户内容、原始 be.789 恢复、Creator 关联均通过 |
| 交付类型 | Player 84 项、Runtime 424 项、Lines 9 项。Adapter 顶层命名类型 970 → 702，减少 268 个，体积减少 30.11% |
| Creator 观察器 | follow 6 项、replay 15 项、be.789 实载 128 项，3 个随包观察器加 1 个作者观察器和 SDK companion，退出码 0 |
| 隔离升级 | 旧指纹 `9abcf5c0747cda7aa1efe086df2ac398c18e8be180ee0d22cb1f59a768e93425` 升至 `49598efa690c5e81ea554644f52d801c943035bad79f33e357e69972a4db1e34`。226 个文件更新，9 个选择保持，未删除用户内容 |
| 单轮本地曲 | Tide Signal Long / Easy 完成一次开局、结算、返回选曲。官方曲卡 471 首，记录 40 首，摘要哈希保持 `ACE3758C00362B2EB5D5DA96F09BCB374E09D2B4C8C00402908518864096394B` |
| 连续本地曲 | 带 Win32 前台守护的 CLI 验证完成 2/2 轮。RunGeneration 1 为 Tide Signal Long / Easy、Miss 14，RunGeneration 2 为 Tide Signal / Easy、Miss 1。两轮均自动暂停一次、原版 Resume 一次、原版 `LevelOverControl.SetDetails` 结算、Return 到 `LevelList`，官方成绩摘要未变。机器记录见 [`focused-cycle.json`](focused-cycle.json)，SHA-256 为 `70C4F788B1A01B2CA876A45A56F5F4491DCC277006870B7D9FF0882F727D6C18` |
| CLI 暂停/重试 | 标准 Player 隔离回归完成 `Pause → Resume → Pause → Retry → Return`。两次结果页均由 `LevelOverControl.SetDetails` 处理，重试后 `RunGeneration=3`，最大控制间隔 29.7811 ms，官方成绩摘要未变。证据见 [`pause-retry-r1`](pause-retry-r1/) |
| CLI 控制回归 r2 | 当前 Player 包再次完成 `Pause → Resume → Pause → Retry → Return`。两次结果页均由 `LevelOverControl.SetDetails` 处理，重试后 `RunGeneration=3`，最大控制间隔 30.8097 ms，超过 50 ms 的间隔为 0，官方成绩摘要未变。证据见 [`cli-control-r2`](cli-control-r2/) |
| Player soak | 1 轮标准 Player 逐模组启停完成。默认、全量和空组合各 10 秒窗口均无不小于 50 ms 的间隔，停用阶段资源计数回到 0。证据见 [`player-soak-r1`](player-soak-r1/) |

## CLI 控制补充

`pause-retry-r1` 使用当前 Player 包和隔离 Unity 副本，命令行完成暂停、继续、再次暂停、
重试和返回选曲。它补充了原有的 `Pause → Back` 证据。两条证据都不代表真实 Steam UI、
手柄或音画同步已验收。

## 未通过或待处理

- 不带前台守护的旧 CLI 运行仍保留 `paused again after two stock resumes`。日志显示第二轮三次 `Application.isFocused=false`，它是启动失焦导致的原版自动暂停，不是练习模组循环暂停。
- 仍需在真实 Steam UI 验证焦点切换、手柄、真人键盘、音画同步和正式版本升级路径。当前连续换曲证据只覆盖隔离副本和 CLI 前台守护。
- 本轮没有实机 Steam UI、手柄、真实键盘、真人音画同步和正式版本升级路径验收。

## 包指纹

- Player executable `e5c163f0f8a86bb0e26652fdf74b00d2cc831bc5137381e4430dd0eb51c5578f`
- Player bundle `fa11903262e45f1969307ddde2f1452708a29cc50ddadfcdcaf0516720c9c469`
- Creator bundle `dc64a042c4afbc9d96a2959e7b24172597799bfc5bb99b89c5cb6d0c320ed6b5`
- LOCAL archive `9301c3bdbf04454ff00501dee5a0f75516f7678f4d767357fa5e57f415df08cb`

详细机器可读记录见 [`results.json`](results.json) 和 [`focused-cycle.json`](focused-cycle.json)。旧 RC 的历史结果不用于替代本次源码验证。
