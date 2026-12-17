# Steam 27110683 的 LOCAL 试玩验证

本次验证对应 [PR #174](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/pull/174) 中的 `a9d470ce`。框架版本 0.4.0，SDK 版本 1.8.0，平台为 Windows x64。下表仅用于核对本地生成的压缩包。CI 会在另一台机器上重新构建普通包和示例。

| 本地交付文件 | SHA-256 |
| --- | --- |
| RizToolbox-LOCAL-0.4.0-Steam27110683.zip | `96f9747c72f8766735e73786b49db90ba44eaa6f4c283f13cbcd91ce34e7d05f` |
| RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip | `2501f6ee62ab83be2606a74515fa987e53c22da475a21152e2009e8da5024873` |
| RizToolbox-Author-1.8.0-Steam27110683.zip | `de259faf662aa2b37844b72420ada1860c55576515fee9ec7bedd75377ef7b33` |

## 从作者包到独立结算

1. 在独立目录解压作者包，两种模板和八个示例分别通过编译和打包。复核 61 项能力、77 个接口、60 条服务查询表达式。LOCAL 文件夹示例 ZIP 包含两个模组和一首示例曲，共 8 个文件。谱面、曲绘、音频和说明文件逐个校验。
2. 在游戏副本中安装 LOCAL 试玩包，核对 16 个候选组件和 206 个已安装文件。普通 Runtime 和 Basic 分别校验 15、21 个文件，它们只提供 LOCAL 浏览和选曲。
3. 将文件夹示例解压到副本。运行 [Test-LocalCatalog.ps1](../../../scripts/diagnostics/Test-LocalCatalog.ps1)，指定 `-RunSong -UseInstalledFolderDemo -NotifyHiddenWindow`。测试插件不登记内容，必须从 `sample.local-library` 中取得 `tide-signal` 的 Easy 谱面。原版界面导航进入选曲页，SDK 对已选版本发出开局请求。使用非批处理的隐藏窗口，开局后只发送一次应用激活通知，不模拟按键。未操作用户的 Steam 安装。
4. 对照 SDK 结果、独立窗口文本读回和原版调用计数。退出码为 0，测试插件移出，启用记录按字节恢复。

| 观测项 | 文件夹导入 | 独立模板曲包 |
| --- | --- | --- |
| 请求至回执 | 17.02 秒 | 18.62 秒 |
| 回执至结算窗口，含游玩 | 12.54 秒 | 12.66 秒 |
| 结算原因与实际判定 | Completed，0 分，1 Miss | Completed，0 分，1 Miss |
| LOCAL 接管 LevelOver | 1 次 | 1 次 |
| 原版结算入口调用增量 | 0 次 | 0 次 |
| 原版最佳成绩摘要 | 471 条，前后一致 | 471 条，前后一致 |

## 安装与恢复

用上版普通 Runtime 的交付 ZIP 作为升级起点，运行 `Test-EngineTransportCandidateInstall.ps1`。29 项隔离测试全部通过，输入文件哈希前后一致。覆盖全新安装、重复安装、升级、写入中断恢复、回滚、校验模式只读、拒绝不匹配的组件以及卸载保留用户修改。安装测试使用临时目录，未在 Steam 安装目录执行升级。

## 尚未验证

本次只验证一首短谱的无按键流程。CLI 直接调用公开 SDK，未模拟点击曲库按钮。需要另测真实打击、长谱、结算后的返回与连续重试。首次请求的耗时仍会影响体验，表中时间包含游戏本身的耗时。Unity 在结算时记录两次 CutOut 未激活，在退出时记录 JobTempAlloc 提示，分配来源待查。
