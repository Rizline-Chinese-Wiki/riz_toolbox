# RizModProject

这个模组读取当前场景，并在场景切换时写一条日志。打开 [Plugin.cs](Plugin.cs) 修改行为，在 [plugin.json](plugin.json) 里声明模组 ID、依赖和能力。

## 先预览，再打包

需要 Creator、.NET SDK 8 和 PowerShell 7.2 或更高版本。在 Creator 目录运行以下命令。项目放在别处时，换成项目的实际路径。

```powershell
.\riz.cmd dev .\RizModProject --offline --preview --once
.\riz.cmd pack .\RizModProject
```

第一条命令在本机执行模组，用模拟场景检查日志。只预览自己信任的代码。第二条命令生成 `RizModProject/bin/packages` 下的 ZIP。把 ZIP 交给玩家即可，SDK 由 Player 提供。

## 在游戏里试用

退出游戏，用 Player 导入 ZIP。重新从 Steam 启动后，在「设置 → 模组 → 已安装」确认 `wiki.hello` 已启用。切换场景后可以在游戏目录的 `BepInEx/RizToolbox/toolbox.log` 中按模组 ID 查找日志。

- 在 `OnEnable` 中获取服务。`ctx.Events.Subscribe` 的订阅随模组停用自动释放。
- `.OrThrow()` 适合必需操作。可选功能请检查 `Success`，根据 `Error.KnownCode` 决定怎么处理失败。
- 遇到 `sdk-identity` 时，请使用与 Player 同一批的 Creator 重新编译模组和依赖。
