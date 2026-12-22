# Creator 试跑 be.789 开发包

目标为 Windows x64、Steam 27110683、RizToolbox 0.4.0 和 SDK 1.8.0。观察插件使用真实的 BepInEx 6 IL2CPP be.789 加载器，场景、开局与结算来自两局模拟事件。未启动 Steam 游戏，也未在游戏进程中加载第三方插件。

## 复测

在 Windows x64 上用 PowerShell 7.2 或更新版本运行。C++ 用例需要 MSVC。将目录替换成解压后的 Creator 和 be.789 路径。

```powershell
$kit = 'D:\Test\Creator'
$bep = 'D:\Test\BepInEx'
$out = Join-Path $env:TEMP ('observer-' + [guid]::NewGuid().ToString('N'))
./scripts/diagnostics/Test-CreatorObservers.ps1 -KitDirectory $kit -BepDirectory $bep -OutputDirectory $out
$zip = Join-Path $out 'packages\received observer.zip'
& "$kit\riz.cmd" doctor --package $zip --from $bep --json
& "$kit\riz.cmd" dev $zip --offline --from $bep --with "$out\Companion"
```

## 核对结果

- 观察插件回归通过 118 项检查，较上一批增加 39 项。由源码构建的开发包包含入口 DLL、清单及声明的私有库。改名后仍能直接读入。入口取自包内文件和元数据。
- `doctor` 复用 Player 的 ZIP 读取规则，核对大小、CRC、路径、根目录、入口元数据、依赖、平台和原生库摘要。JSON 标明未执行插件、不可安装到 Player。普通 Player 检查仍拒绝两份开发包。
- 托管观察插件和独立 SDK 模组收到同一组模拟事件。两局分数为 400000、800000。原生示例仅在指定 `--allow-native` 的那一次加载 RizScore.dll，加载一次，离目标分数还差 350000、0。再次启动未指定开关时仍拒绝运行。
- 改写版本、依赖、ID、成绩策略、原生 DLL 内容，或加入大小写重复、跨目录、链接、未声明条目均被拒绝。试跑后核对了原 ZIP 和源码项目配置。独立进程仍有当前用户的权限，只应试跑可信来源的插件。

## 交付校验

用本批源码重新发布 Creator、常规 Player 和本地游玩版 Player。首轮组合测试使用了前一批的示例收据，按预期拒绝。随后从当前 Creator 编译全部 13 份示例。七种不匹配及生成前拦截均通过。解压新 Creator 后逐文件比对 CLI 和独立宿主，确认与运行 118 项回归的文件一致。

两种安装器各有九个随包模组，常规版 224 个载荷文件，本地游玩版 226 个。两版均通过单文件自检、窗口布局与练习模组预检。96 项安装检查全部通过，包含升级中断恢复、保留导入曲目和主题、旧 be.789 启动文件逐字节还原。安装测试使用临时根目录，在其中复制必要的程序文件、恢复旧环境，没有写入游戏安装目录。

详见 [results.json](results.json)。
