# 离线试用模组设置与共用 SDK 缓存

适用于 Windows x64、Steam 27110683、RizToolbox 0.4.0、SDK 1.8.0。验证使用本次生成的 Creator ZIP，在独立目录解压并核对 155 个文件。Player 与 SDK 的指纹见[本次记录](results.json)。

## 作者能看到什么

按[判定统计教程](../../../templates/author-kit/README.md#让玩家控制是否显示统计)在 `TimingDemo` 注册开关，然后运行以下命令。

```powershell
.\riz.cmd dev TimingDemo --offline --preview --setting wiki.timing/showTiming=false --once
```

测试脚本基于两个独立的 timing 模板注册同名开关和列表，在文字回调中读取设置。

- 关闭第一个模组的显示后，两个模拟局次的普通和本地结算均没有统计行。
- 指定第二个模组的 `format=brief`，普通结算同时显示 `studio.options-long` 与 `studio.other-brief`。本地结算受长度限制，只能显示第一段。再开预览，恢复默认值。
- 省略预览模式、未加载的模组、非法字符、不匹配的选项大小写、无效布尔值和不存在的设置均被拒绝。
- 复用 Player 的设置注册、变更请求、确认校验、配置写入和读取。确认动作在预览中模拟，配置目录随正常退出清理。宿主停用后检查生命周期令牌，避免对已停用的模组再次发起调用。

## 构建与验证

7 个独立项目共用一个 SDK 包缓存，包含 713 个文件，合计 78,997,759 字节。测试比对各项目 `project.assets.json` 的实际路径和 SDK 包 SHA-256。切换同版本号的不同 SDK 包时，按包摘要选择目录。未改变普通玩家安装路径。

```powershell
./scripts/diagnostics/Test-CreatorSettings.ps1 -Cli "$kit/tools/creator/riz.dll" -OutputDirectory "$out/settings"
$env:RIZ_CREATOR_CACHE = (Resolve-Path "$out/settings/shared cache").Path
./scripts/diagnostics/Test-CreatorPair.ps1 -Cli "$kit/tools/creator/riz.dll" -OutputDirectory "$out/pair"
./scripts/diagnostics/Test-CreatorObservers.ps1 -KitDirectory $kit -OutputDirectory "$out/observer rerun" -BepDirectory $bep
```

`$kit` 指向解压后的 Creator，`$out` 为新的临时输出目录，`$bep` 为 be.789 的 BepInEx 目录。观察插件检查需要 Windows x64 C++ 工具链。双模组验证涵盖依赖顺序、保存重编译和清单改变时停止监听。首轮观察插件测试未留下结束记录，已用同一 ZIP 单独重跑并通过 79 项检查。使用实际 be.789 加载器和模拟局次。未启动 Steam 版游戏，本次不验收实机输入、界面布局或帧耗时。
