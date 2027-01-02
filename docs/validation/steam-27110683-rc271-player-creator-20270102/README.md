# Steam 27110683 RC271 Player / Creator 离线验收

日期为 2027-01-02。对象是提交 `19a691e1f01e0fea85ec120a88347e205a74bbfa` 生成的 RC271 LOCAL 包。

## 结论

Player、Creator、交付类型检查和隔离升级均通过。隔离副本中的第一轮本地曲目流程也走通了开局、自动暂停后的继续、结算、原版返回选曲和成绩快照保持。连续第二轮在自动暂停后连续两次恢复仍停留在暂停状态，探针按失败退出，进程以 0 退出且安装与用户配置恢复不变。因此本次是 **RC 验证完成，连续换曲仍待修复**，不是正式发布验收。

本轮只使用 `D:\riz-m2\local-27110683-1216\fresh-standard-r40\game` 隔离副本和 CLI 探针，没有安装或启动 Steam 中的 Rizline，也没有操作真实游戏 UI。

## 已通过

| 范围 | 结果 |
| --- | --- |
| Player 全新安装 | 109 项。226 个归属文件、9 个随包模组、备份/修复、卸载保留用户内容、原始 be.789 恢复、Creator 关联均通过 |
| 交付类型 | Player 84 项、Runtime 424 项、Lines 9 项。Adapter 顶层命名类型 970 → 702，减少 268 个，体积减少 30.11% |
| Creator 观察器 | follow 6 项、replay 15 项、be.789 实载 128 项，3 个随包观察器加 1 个作者观察器和 SDK companion，退出码 0 |
| 隔离升级 | 旧指纹 `9abcf5c0747cda7aa1efe086df2ac398c18e8be180ee0d22cb1f59a768e93425` 升至 `49598efa690c5e81ea554644f52d801c943035bad79f33e357e69972a4db1e34`。226 个文件更新，9 个选择保持，未删除用户内容 |
| 单轮本地曲 | Tide Signal Long / Easy 完成一次开局、结算、返回选曲。官方曲卡 471 首，记录 40 首，摘要哈希保持 `ACE3758C00362B2EB5D5DA96F09BCB374E09D2B4C8C00402908518864096394B` |

## 未通过或待处理

- 连续第二轮本地曲在自动暂停后两次 stock resume 仍报告 `paused again after two stock resumes`。这次探针没有把它伪装成通过。
- 需要继续定位失焦/自动暂停与 LOCAL 重试的边界，再跑连续换曲、音频重叠、长时间资源增长和非零成绩对照。
- 本轮没有实机 Steam UI、手柄、真实键盘、真人音画同步和正式版本升级路径验收。

## 包指纹

- Player executable `e5c163f0f8a86bb0e26652fdf74b00d2cc831bc5137381e4430dd0eb51c5578f`
- Player bundle `fa11903262e45f1969307ddde2f1452708a29cc50ddadfcdcaf0516720c9c469`
- Creator bundle `dc64a042c4afbc9d96a2959e7b24172597799bfc5bb99b89c5cb6d0c320ed6b5`
- LOCAL archive `9301c3bdbf04454ff00501dee5a0f75516f7678f4d767357fa5e57f415df08cb`

详细机器可读记录见 [`results.json`](results.json)。旧 RC 的历史结果不用于替代本次源码验证。
