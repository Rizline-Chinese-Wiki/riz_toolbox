# 后台播放

先让游戏处于前台并正式开局，再切到其他窗口。模组在游玩场景内保留原版播放，手动暂停仍然有效。漏掉的音符会正常计入 Miss。

## 安装与停用

该模组为可选安装，Runtime 和 Basic 均不默认携带。解压示例集内的 `riz.background-play-*.zip` 到游戏的 `BepInEx/RizToolbox/mods/`。目录下应有 `riz.background-play/plugin.json` 和 `riz.background-play/BackgroundPlay.dll`。旧版同名目录请先移出，避免混装。

也可在解压的作者包里直接编译并首次部署。

```powershell
./New-RizMod.ps1 -Project ./samples/BackgroundPlay -GameDirectory $game
```

开发者模式下，使用以下两条命令分别启用和停用。宿主会保存选择。停用时自动释放窗口和场景订阅。

```powershell
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginId riz.background-play -AwaitActivation
./Send-HostCommand.ps1 -GameDirectory $game -Action disable -PluginId riz.background-play
```

## 使用范围

- 只在 Windows 的当前游戏窗口生效。同一时刻只允许一个持有者。
- 切出时已在选曲页、尚未获得窗口焦点或已经暂停的情况下，模组不会抢回窗口或自动按继续。回到游戏后手动继续。
- [源码](../../templates/author-kit/samples/BackgroundPlay/Plugin.cs) 只申请 SDK 的 `riz.window.background-play` 和 `riz.lifecycle.observe`。仓库项目和作者包使用同一份实现。
