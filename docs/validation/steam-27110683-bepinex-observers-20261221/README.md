# BepInEx be.789 隔离实测

本次定位问题时临时替换了隔离副本的 Loader，并手动对齐测试收据的 MVID，仅验证插件发现和回调。完整安装器修复、自动生成收据与重试实测见[同批次 Player 和 Creator 验证](../steam-27110683-player-creator-alignment-20261221/)。

日期 2026-12-21。目标为 Steam build 27110683，SDK 1.8.0，使用独立于 Steam 安装的临时游戏副本。没有改动真实 Steam 游戏目录，也没有操作账号。

本轮修复了 BepInEx 元数据扫描缺少游戏随附 CoreCLR 引用目录的问题。观察插件启动前把隔离游戏的 dotnet 目录加入 Mono.Cecil resolver，并把 BepInEx 启动错误转发到宿主诊断。收据仍校验当前 Player 的 MVID、固定 vendor 哈希和每个插件文件，禁止旧 Player 收据混用。

当前源码构建的 Loader 在隔离副本完成一次 LOCAL 曲目流程。三个只读 be.789 观察插件均加载，记录了 4 个场景、1 次开局和 1 次结束，结果返回 LevelList。成绩模式为 hidden，原版结果调用为 0，471 条官方成绩摘要保持不变。完整回调见 be789-callbacks.log，宿主快照见 latest.json，摘要见 result.json。

离线回归结果如下。

- Compatibility tests passed.
- Python diagnostics 88 tests OK.
- Test-LocalCatalogEvents.ps1 3 checks passed.
- Test-BepInExCoexistence.ps1 shared 13, missing 12, wrong-root 4 and community catalog 18 checks passed.

这份证据只覆盖隔离副本中的 LOCAL 示例和 be.789 观察回调。第三方插件准入、原生插件安全性以及真实 Steam 发行包仍需单独验收。
