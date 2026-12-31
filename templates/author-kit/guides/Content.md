# 内容创作

[返回 Creator](../README.md)　·　请在解压后的 Creator 根目录运行命令。

[直接放入自制谱](#直接放入自制谱)　·　[不写代码制作主题](#不写代码制作主题)　·　[从 C# 发布 LOCAL 曲包](#从-c-发布-local-曲包)

## 直接放入自制谱

已安装 0.4.0 后，退出游戏，把 `RizToolbox-LOCAL-Folders-0.4.0-Steam27110683.zip` 解压到游戏根目录。已有同名曲包时请保留自己的文件。压缩包内含导入模组、LOCAL 浏览器和一首示例曲，不会修改启用列表。将 `$game` 设为游戏目录。启动游戏后在主菜单或选曲页停留，在作者包目录运行下面的命令，或在模组管理界面启用这两个模组。

```powershell
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'sample.local-library,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
```

确认两行 `Succeeded` 都是 `True`。如果第一项失败，第二项不会发送，先查看返回的 `Message`。从游戏主菜单点 **开始**，进入选曲页，在顶部曲包栏点 **本地谱**，选择 **Tide Signal** 和 **Easy**。普通 Runtime 和 Basic 可浏览、切换难度。

使用支持本地开局的 LOCAL 试玩包时，在原版曲卡上点 **PLAY**。准备期间重复点击只提交一次。请求发出前切换曲目或难度、退出本地谱、离开选曲页、撤回曲目或停用浏览器都会取消请求。看到「开局中…」后请等游戏切场。打完后确认可重试，取消可返回选曲页。

### 用自己的音乐制作三难度曲包

在 Creator 解压目录打开 PowerShell。准备好自己的音乐、曲绘和 Rizline 谱面。转换音频需要把 FFmpeg 的 `ffmpeg` 和 `ffprobe` 加入 PATH。成品交给玩家时只需发 ZIP。

```powershell
.\riz.cmd new my-song --template song --charts easy,hard,insane --audio "D:\Music\我的音乐.ogg"
```

打开 `my-song` 文件夹，按下表替换示例。三个难度起初是相同的示范谱，工具不会自动编谱。只做一个难度时可用 `--charts hard`，它会保留 HARD 的原版编号 1。

| 文件 | 用途 |
| --- | --- |
| `song.json` | 改写曲名、曲师、画师、主题色，以及每张谱的谱师、MaxHit 和 MaxScore。这两个数需要谱师填写 |
| `music.ogg` | 新建时复制进来的音频，保留原文件 |
| `cover.png` | 曲绘 |
| `easy.json`、`hard.json`、`insane.json` | 各难度的独立谱面 |

```powershell
.\riz.cmd check my-song
.\riz.cmd build my-song --output .\preview
.\riz.cmd pack my-song --output .\packs
```

`check` 报告各难度的 BPM、音符数、音频和资源开销。`build` 将玩家所需的文件写入 `preview\my-song`，可试听其中的 `song.wav`。`pack` 直接从源目录生成 `packs\my-song.zip`，可以跳过预览。目标已存在时另选输出目录。游戏关闭后可运行 `.\riz.cmd install my-song --game "D:\SteamLibrary\steamapps\common\Rizline" --keep-both`，或在 Player 里导入 ZIP。

**换音乐时**，目录中只留一份 `music.ogg`、`music.flac`、`music.mp3`、`music.wav` 或合规的 PCM16 `song.wav`。若有两份，使用 `--audio "完整文件路径"` 指定本次音频。曲包内只保留一份 `song.wav`，源文件不变。原样使用 `song.wav` 时无需 FFmpeg。`--mono` 会请求单声道转换。

### 检查和打包自己的曲目

解压作者包，在根目录打开 PowerShell 7.2 或更高版本，需要 .NET 8。下面的命令会创建可编辑的 `my-song` 文件夹。把曲名、作者、难度和计数填入 `song.json`，替换谱面、曲绘和音频。标题、曲师、画师和谱师支持中文。

```powershell
./New-RizSong.ps1 ./samples/LocalLibrary/Charts/tide-signal -Folder ./my-song
./New-RizSong.ps1 ./my-song
./New-RizSong.ps1 ./my-song -ArchivePath ./my-song.zip
```

不传输出参数时只检查。报告列出每个难度的 BPM、线数、音符数、作者填写的 MaxHit 和 MaxScore，以及音频时长、采样率和声道数。报告中的 `retainedBytes` 是曲库登记预算，`uploadBytes` 是选中这首歌后上传音频与曲绘的预算，两项都不代表整个游戏的内存占用。加 `-Json` 可给其他工具读取。工具与游戏内的导入模组共用曲包格式，并使用框架的谱面、PNG 和 WAV 读取代码。检查通过后，实际开局仍取决于当前游戏版本、场景和原版解析结果。

ZIP 从 `BepInEx/` 开始，只含这一首歌的清单、曲绘、音频和引用的谱面。接收方先安装 LOCAL Folders 示例。已有同名内容时，请保留原文件，用 `-Id my-song-2` 另存。也可以关掉游戏后直接部署到装有导入模组的游戏目录，省去压缩和解压。

```powershell
./New-RizSong.ps1 ./my-song -GameDirectory $game
```

部署前会估算整个文件夹曲库的资源数和登记占用。格式不合法的其他曲目列入 `warnings`。此估算不含其他模组和上一局仍然持有的资源。工具不会改动启用列表，也不会覆盖已有曲目或压缩包。

### 直接导入单曲 ZIP

作者包的 `New-RizSong.ps1` 也可以直接读取收到的曲包。先检查，再退出游戏并指定已安装 LOCAL 文件夹模组的游戏目录。无需把收到的 ZIP 解压到游戏目录。

```powershell
./New-RizSong.ps1 ./my-song.zip
./New-RizSong.ps1 ./my-song.zip -GameDirectory $game
```

如果已有同名曲目，默认保留旧曲目并停止。希望安装两份时，使用下面的命令。第一次重名会尝试 `my-song-2`，已占用则继续顺延。返回值的 `id` 和 `destination` 给出实际 ID 和安装位置。目录名按大小写不敏感处理，最长 64 个字符。也可以用 `-Id my-remix` 明确指定新 ID。

```powershell
./New-RizSong.ps1 ./my-song.zip -GameDirectory $game -KeepBoth
```

同名曲目在 LOCAL 列表中会带上方括号标记，例如 `[my-song]` 和 `[my-song-2]`。收藏按曲目分别保存，筛选后仍能看到标记，开局提示和独立结算也会标明选中的是哪一份。

支持本工具生成的单曲 ZIP、只有一个曲目文件夹的 ZIP，以及直接把 `song.json` 和资源放在压缩包根目录的 ZIP。后两种分别用文件夹名和 ZIP 文件名（不含扩展名）作为默认 ID。如果 `song.json` 在根目录，`my-song (1).zip` 会按 `my-song` 导入。下载时附加的括号数字与本地曲库的重名编号分开计算。要使用其他 ID，或文件名含中文时，可加 `-Id` 指定英文或数字开头的 ID。曲名和作者仍可用中文。

单个 ZIP 最大 64 MiB。只接受曲目清单、曲绘、WAV 和清单引用的谱面。曲库模组安装包、多首歌、额外文件、重复文件名、链接和损坏的内容会被拒绝。需要改动曲包时，先用 `-Folder ./my-remix` 生成一份独立副本，再对该目录使用 `-Audio` 等选项。

### 转换长音频

若已有合规的 `song.wav`，默认原样复制，无需 FFmpeg。指定 `-Audio` 时，需在 PATH 中提供 `ffmpeg` 和 `ffprobe`，支持本地 WAV、FLAC、MP3、OGG。

```powershell
./New-RizSong.ps1 ./my-song -Audio ./music.flac -ArchivePath ./my-song.zip
./New-RizSong.ps1 ./my-song -Audio ./music.ogg -Mono -Folder ./my-song-mono
```

转换时优先保留源采样率和声道数。若超出预算，工具会尝试较低的常用采样率，输出为 PCM16 WAV。显式加 `-Mono` 才会混为单声道。无法完整放入时会报错。采样率降低会影响高频细节，转换后请试听并检查谱面偏移。原音频保持不变。

### 文件和难度

也可以直接复制示例到下面的曲库目录，替换文件后重新进入选曲页。

```text
BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts/
└─ tide-signal/
   ├─ song.json
   ├─ song.wav
   ├─ cover.png
   └─ chart.json
```

- `song.json` 填写曲名、曲师、画师、`#RRGGBB` 主题色和 `charts` 数组。每个难度一项，`id` 不重复，`file` 指向同目录的谱面 JSON。难度索引 `difficultyIndex` 为 0、1、2，`maxHit` 和 `maxScore` 使用谱面作者提供的值。
- 曲卡下方的难度名取自 `name`，例如 `"Hard"`。大字等级取自可选的 `level`，接受一至两位数字和可选的加号，例如 `"5"`、`"12+"`。未填时显示 `-`。如需指定定数，另填数字 `rating`，例如 `12.75`。
- 使用 PCM16 WAV（最多 32 MiB）、RGBA8 PNG（最多 16 MiB）和 Rizline v0 谱面（每份最多 4 MiB）。每个导入模组最多登记 32 项资源，合计保留预算为 64 MiB。音频和曲绘各算一项，每张谱面再算一项。
- 文件夹曲库使用 `wav.pcm16` 第 2 版。登记时扫描文件并保存摘要，音频按 2 KiB 计入登记预算。开局时重新核对文件，分块填充 Unity 的完整音频剪辑。重试复用同一份打开的文件，退出并完成清理后才能替换它。游戏中请勿修改曲包。
- 单曲音频与曲绘的上传预算共 64 MiB。44.1 kHz 双声道 PCM16 每秒 176,400 字节，小曲绘时约能放 190 秒。大曲绘会降低可用时长。直接调用 SDK 时，`wav.pcm16` 第 1 版仍在登记时解码，文件限 16 MiB。
- 进入主菜单或选曲页后，歌曲会逐首出现。导入时可以继续操作。开局会取消剩余导入，回到菜单后会重新检查文件名、长度和修改时间。若复制时保留了原时间且大小不变，可停用再启用导入模组。删除该曲的 `song.json` 即可让它在下次刷新时下架。
- 编写导入模组时可参考 [LocalLibrary](../samples/LocalLibrary/Plugin.cs)。在主线程提交 `ListAsync`、`ReadAsync` 和 `RegisterBatchAsync`，只在任务完成后处理结果。不要在游戏主线程阻塞等待。后台负责文件读取与校验，原版谱面解析和登记仍在主线程执行。
- 更新期间会同时保留新旧资源。若某首歌无法导入，在 `toolbox.log` 中搜索 `LOCAL rejected` 和文件夹名。检查格式或缩小资源后重新进入选曲页。

### 在自己的模组读取本地成绩

在 `plugin.json` 中声明 `riz.content.local.catalog` 和 `riz.services` 后，通过 `ctx.LocalCatalog.Read()` 获取曲目快照，在玩家选择难度后查询「本地谱入口」提供的服务。下面的方法在主线程调用。停用或重载后要重新解析服务。

```csharp
static string BestScore(ModContext ctx, LocalSongChartSnapshot chart)
{
    if (chart.ScoreKey is not { } key) return "未提供计分信息";
    var browser = ctx.Mods.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
    if (browser.Descriptor?.ProviderId != LocalSongBrowser.Provider || browser.Service is null)
        return "请启用本地谱入口";
    var score = browser.Service.ReadScore(key);
    if (!score.Success)
        return score.Error?.Code == ErrorCode.NotReady ? "正在读档" : "暂时无法读取成绩";
    if (score.Value is not { } record) return "还没有本地记录";
    string best = record.Best is { } clear ? $"最佳 {clear.Score}" : "尚未通关";
    return record.SessionOnly ? best + "（仅本次运行）" : best;
}
```

`record.Latest` 包含最近一次通关或失败的完整计数。`ScoreKey` 只用于匹配相同内容。主菜单和选曲页都能查看本地成绩。只有在选曲页才会显示「在选曲页定位」。玩家明确选择定位后，在弹窗释放焦点的下一帧调用 `browser.Service.ShowChart(song.Song, song.Revision, chart.Id)`。它只定位，不启动游戏。收到 `Conflict` 时等待其他弹窗关闭，收到 `TargetExpired` 时重新读取目录。可参考 [ModManager 的本地内容菜单](../samples/ModManager/Plugin.cs)。

### 读取或操作自制谱结算

用 `RequestPlayWithResult()` 保存本局的结果句柄。在主线程调用 `Read()` 读取结果。需要响应玩家操作时，`RequestReturn()` 请求回到选曲页，`RequestRetry()` 返回新一局的句柄。两者都触发当前结算页的原版按钮。拿到结果时按钮可能还在入场动画中。收到可重试的 `NotReady` 时，等页面就绪再试。每局只接受一次操作，受理后请等场景切换。完整示例见[LOCAL 结算操作](https://github.com/Rizline-Chinese-Wiki/riz_toolbox/blob/main/docs/Audio-content.md#从-local-结算返回或重试)。

## 不写代码制作主题

```powershell
.\riz.cmd new mint-sky --template theme
.\riz.cmd check mint-sky
.\riz.cmd pack mint-sky --output .\packages
```

修改生成的 `theme.json` 后重新检查。保留 `schemaVersion`、`targetSteamBuildId` 和唯一的 `id`，把 `name` 改成显示名。`color` 接受 `#RRGGBB` 或 `#RRGGBBAA`，`menuButtons: true` 把它应用到已登记的原版菜单按钮。也可以用 `targets` 数组指定至多 16 个准确的 `game.ui/` 或 `game.menu/` 颜色键。省略颜色和对应目标则不改动颜色。

需要替换原版 UGUI 图片或字体时，可按以下结构编写。示例中的 `Background` 和 `Title` 仅说明格式，实际填写目标场景中已验证的游戏对象名称。

```json
{
  "schemaVersion": 1,
  "targetSteamBuildId": 27110683,
  "id": "sky",
  "name": "晴空",
  "priority": 10,
  "background": { "scene": "MainMenu", "name": "Background", "png": "sky.png" },
  "fonts": [{ "scene": "MainMenu", "name": "Title", "builtin": "Arial.ttf" }]
}
```

- PNG 与清单放在同一层，文件名使用小写字母、数字或短横线。单张最大 1 MiB、2048 × 2048，限非交错 RGB/RGBA 8 位。`sprites` 是与 `background` 同结构的数组，二者总计最多 8 个目标。只打包清单和被引用的图片。
- 字体只能引用原版可用的 `Arial.ttf` 或 `LegacyRuntime.ttf`。场景名与对象名区分大小写。缺失或同名冲突时不强行覆盖。优先级从 -1000 到 1000，离开场景或停用时交还原版资源。
- 用 Player 的「导入 ZIP」安装，或者退出游戏后执行 `.\riz.cmd install mint-sky --game "<游戏目录>"`。安装新主题会启用「自定义主题」。同名可共存，同 ID 不覆盖。在主菜单或选曲页的「设置 → 模组 → 本地内容 → 切换主题」选择已导入的项目。可在「已安装」停用「自定义主题」。

## 从 C# 发布 LOCAL 曲包

### 导入成品示例曲

如果想先看效果，可以在 GitHub Actions 的 Windows 构建页面下载 **`TideSignal-LOCAL-Mods.zip`**（里面自带示例曲 `demo.tide-signal` 和选曲窗口 `tools.local-catalog`）：

1. 关闭游戏，把压缩包里的两个文件夹解压到 `<游戏目录>/BepInEx/RizToolbox/mods/`。
2. 启动游戏，按下面的“启用并查看曲目”步骤启用 `demo.tide-signal` 和 `tools.local-catalog`。

> 目标为 Steam 27110683、框架 0.4.0 和 SDK 1.8.0。普通包支持注册、浏览与选谱。旧版引擎候选包有独立的版本限制，请勿混装。

### 用模板做自己的自制谱曲包

`riz-song` 模板自带一首示例曲（含谱面、音频、封面）。建议先原样编通，再替换 `assets/` 里的文件并改 `Plugin.cs` 中的曲目信息：

```powershell
dotnet new install ./templates/riz-song
dotnet new riz-song --name MyTrack --PluginId indie.my-track --output ./MyTrack
dotnet restore ./MyTrack/MyTrack.csproj --configfile ./NuGet.Config --packages ./.packages
dotnet build ./MyTrack/MyTrack.csproj -c Release --no-restore
```

安装曲包和选曲窗口（先关闭游戏）：
1. 把 `MyTrack/bin/Release/net6.0/` 里的 `MyTrack.dll`、`plugin.json` 和整个 `assets/` 放到 `<游戏目录>/BepInEx/RizToolbox/mods/indie.my-track/`。
2. 把本包的 `tools/tools.local-catalog/` 整个复制到 `<游戏目录>/BepInEx/RizToolbox/mods/`。

### 启用并查看曲目

在作者包目录打开 PowerShell 7.2 或更新版本，启动游戏后执行以下命令。把路径和曲包 ID 改成自己的配置。

```powershell
$game = 'D:/SteamLibrary/steamapps/common/Rizline'
./Send-HostCommand.ps1 -GameDirectory $game -Action enable -PluginIds 'indie.my-track,tools.local-catalog' -WaitSeconds 30 -AwaitActivation
```

- 命令依次启用曲包和浏览器。确认两条回执的 `Succeeded` 均为 `True`。遇到失败时先看 `Message`，也可以在游戏目录的 `BepInEx/RizToolbox/status.json` 里核对插件状态。
- 进入 **开始 → 本地谱**，选择 **Tide Signal** 和 **Easy**。普通包仅能浏览和选谱，曲卡会隐藏 **PLAY**。用 `ILocalCatalogSelectionService.CheckPlaySupport()` 查询宿主是否支持开局。曲包无需声明工坊替换权限。

替换成自己的谱面/音频/封面的具体格式要求，以及没看到曲目时的排查步骤，见生成项目里的 `README.md`。
