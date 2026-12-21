# Creator 连续保存与游戏内重载

2026-12-21，在 Steam 27110683 隔离副本上使用 Player 本地游玩版和新打包的 Creator。SDK 1.8.0。安装指纹、Creator 包哈希、两次会话的 DLL 哈希及检查结果见 [result.json](result.json)。

## 复现步骤

1. 解压 Creator ZIP，运行 `Test-CreatorCommands.ps1`。离线编译和预览都覆盖编译失败、编辑器原子替换、相同内容重存和编译期间再次保存。预览还检查普通与 LOCAL 结算、回调异常和下一轮恢复。
2. 使用已导入 Tide Signal 的隔离副本，退出游戏后运行 `riz dev --panel on --game <副本>`。使用 `scripts/diagnostics/Test-ManagedReload.ps1`，指定 `-IsolatedGameDirectory`、`-KitDirectory`、全新的 `-Out` 与 `-UseCreator -ContinuousSaves`。先加 `-OpenSettings`，第二次换新输出目录并改用 `-ShowLocalChart`。
3. 两轮都使用 Creator 的 `new`、`install` 和 `pack`。在选曲页持续运行 `riz dev`，先引入编译错误，再由测试项目的 MSBuild 目标在中间版编译完成时写入最终源码。验证游戏加载的文件与提前单独打包的 DLL 完全一致。
4. 再次保存相同源码，随后只改开发项目的清单，确认监听器停止。退出后运行 `riz dev --panel off --game <副本>`，核对运行配置和启停清单与测试前逐字节一致。

## 实测结果

两轮都在原会话内完成。编译失败时已启用的模组继续运行。中间版被跳过一次，最终版重载一次。每轮只有初始版与最终版两条激活记录。旧 DLL 备份、最终 DLL 和清单核对通过。重复保存未重载，清单变化后监听器按预期退出。两个游戏进程均正常退出。

| 场景 | 观测 |
| --- | --- |
| 原版设置页 | 设置只打开一次，重载前后选曲场景代次均为 3。四项音量保持可写，旧服务释放后生成新实例。 |
| 本地曲卡 | 两次打开 Tide Signal EASY，切换浏览器实例后两次拒绝过期请求，停用后回收浏览器资源。 |

本次用可重复的文件保存操作触发监听器。未模拟特定编辑器、实体键盘输入或画面布局。编译结束后已交给游戏的重载仍按原流程等待回执。
