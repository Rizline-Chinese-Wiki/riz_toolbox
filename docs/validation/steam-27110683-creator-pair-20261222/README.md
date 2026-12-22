# 在同一局预览两个 SDK 模组

Steam 27110683，Player 0.4.0，Creator / SDK 1.8.0。解压 Creator 后，在根目录运行以下命令。预览会执行两个项目的代码，限用可信项目。

```powershell
.\riz.cmd new HudDemo --template hud --id studio.live
.\riz.cmd new TimingDemo --template timing --id studio.timing
.\riz.cmd dev HudDemo --offline --preview --with TimingDemo --once
```

- 两份独立模板共用两局模拟数据。HUD 按游玩、暂停、继续更新。普通结算和本地结算首局均显示 Fast 3、Late 1，次局均提示没有采集到判定数据。
- 依赖用例中，`studio.counter` 依赖 `studio.shared`。它们注册同名区域，前者和后者分别得到 1 行和 3 行。普通结算两者均显示，较短的本地结算中前者明确返回 `OutOfSpace 0/1`。两局共记录 20 条位置与占用结果。
- 监听期间只保存第二个项目即可重新预览。改动清单会结束监听，两个项目的临时构建目录均清空。重复路径和重复 ID 被拒绝。对两个项目分别改动 DLL 和清单，再检查缺失依赖、版本不符和额外文件，共 7 次在加载前拒绝。
- 原有 be.789 的 Signal 与 Companion 模板仍可共同完成两局离线回调。13 份示例在独立目录构建，7 个共用模组的载荷与已安装的测试 Player 一致。另有 7 项 Player 配对错误按预期拒绝。

本地 CLI 套件执行到预览监听时外部进程中断。核对源码和压缩包后，从新的预览监听目录继续执行至末尾，未将中断记作成功。当前运行时与 SDK 引用未变，未重新安装或启动游戏。离线数据不验证实际画面、键鼠或手柄输入。见[校验结果](results.json)。

仓库内可运行 `scripts/diagnostics/Test-CreatorCommands.ps1 -KitDirectory <解压目录> -OutputDirectory <新目录>` 复测命令与双模组监听。
