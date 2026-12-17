# 文件夹音频的登记内存对照

为了排除游戏和其他模组的影响，用同一批 `RizToolbox.AudioContent.Tests` 输出运行一个独立小程序。每次仅测试一个版本，使用真实的内容登记服务和现有测试上下文。反射只用来构造测试夹具并取得服务。普通模组从上下文获取服务即可。

把下方两个文件放到空目录。在 PowerShell 中把 `$bin` 设为音频与内容测试输出的绝对路径。目录中需要五个同批程序集。把 `$long` 设为[长谱测试](README.md#复核)生成的 `easy/installed-song/song.wav` 的绝对路径。程序会在系统临时目录中复制文件，每次运行结束后删除这些副本。

```powershell
$env:DOTNET_PROCESSOR_COUNT = 1
ffmpeg -hide_banner -nostdin -v error -n -i $long -t 90 -c:a pcm_s16le -bitexact ./90s.wav
dotnet build ./Compare.csproj -p:SnapshotBin="$bin" -c Release --nologo -m:1
foreach ($i in 1..3) {
    dotnet ./bin/Release/net8.0/Compare.dll 1 2 ./90s.wav
    dotnet ./bin/Release/net8.0/Compare.dll 2 2 ./90s.wav
}
dotnet ./bin/Release/net8.0/Compare.dll 2 10 $long
```

## 观测结果

`bytes` 是单个文件大小，`retained` 和 `allocated` 是所有文件合计的字节数。预热、复制与主动回收均在计时区间外。堆差值会受到运行时和缓冲池状态影响，不能当作精确的对象大小。

```jsonl
{"version":1,"count":2,"bytes":15876044,"retained":63504816,"allocated":95406848,"milliseconds":69.7706}
{"version":2,"count":2,"bytes":15876044,"retained":992,"allocated":150312,"milliseconds":47.8316}
{"version":1,"count":2,"bytes":15876044,"retained":63504816,"allocated":95406848,"milliseconds":71.6978}
{"version":2,"count":2,"bytes":15876044,"retained":992,"allocated":150312,"milliseconds":55.4032}
{"version":1,"count":2,"bytes":15876044,"retained":63504816,"allocated":95406848,"milliseconds":61.9867}
{"version":2,"count":2,"bytes":15876044,"retained":992,"allocated":150312,"milliseconds":51.3518}
{"version":2,"count":10,"bytes":21212144,"retained":5496,"allocated":752480,"milliseconds":350.534}
```

## Compare.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <UseAppHost>false</UseAppHost>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="RizToolbox.Sdk"><HintPath>$(SnapshotBin)/RizToolbox.Sdk.dll</HintPath></Reference>
    <Reference Include="RizToolbox.Core"><HintPath>$(SnapshotBin)/RizToolbox.Core.dll</HintPath></Reference>
    <Reference Include="RizToolbox.Runtime"><HintPath>$(SnapshotBin)/RizToolbox.Runtime.dll</HintPath></Reference>
    <Reference Include="RizToolbox.Adapter"><HintPath>$(SnapshotBin)/RizToolbox.Adapter.dll</HintPath></Reference>
    <Reference Include="RizToolbox.AudioContent.Tests"><HintPath>$(SnapshotBin)/RizToolbox.AudioContent.Tests.dll</HintPath></Reference>
  </ItemGroup>
</Project>
```

## Compare.cs

```csharp
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using RizToolbox.Sdk;

// Build against the same offline tests as the frozen candidate. Only use
// reflection to get the existing main-thread test context and provider.
var version = int.Parse(args[0]);
var count = int.Parse(args[1]);
if (version is not (1 or 2) || count is < 1 or > 10) return 2;
var type = Assembly.Load("RizToolbox.AudioContent.Tests").GetType("Fixture", true)!;
using var fixture = (IDisposable)Activator.CreateInstance(type, new object?[] { null })!;
using var context = (IDisposable)type.GetMethod("Context")!.Invoke(fixture, new object[]{"sample.measure"})!;
var store = type.GetField("Content")!.GetValue(fixture)!;
var directory = (string)type.GetField("Directory")!.GetValue(fixture)!;
var api = (ILocalContentProviderService)store.GetType().GetMethod("ForPlugin",
    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(store, new object[]{context})!;
var input = Path.GetFullPath(args[2]);
var bytes = new FileInfo(input).Length;
var requests = new LocalContentRequest[count];
var registrations = new ILocalContentRegistration[count];
for (var i = 0; i < count; i++)
{
    var name = $"music-{i}.wav";
    File.Copy(input, Path.Combine(directory, name), overwrite: false);
    requests[i] = new($"music-{i}", LocalContentKind.Audio, "wav.pcm16", version,
        new(ContentFileArea.Package, name) { MaximumBytes = (version == 1 ? 16 : 32) * 1024 * 1024 });
}
var warm = api.Register(requests[0] with { Id = "warm", File = new(ContentFileArea.Package, "tone.wav") });
if (!warm.Success) throw new InvalidDataException(warm.Error!.Message);
warm.Value!.Dispose();
if (api.GetPublished().Value!.Count != 0) throw new InvalidDataException("Warmup retained an entry.");
var sw = new Stopwatch();
var before = GC.GetTotalMemory(true);
var allocated = GC.GetAllocatedBytesForCurrentThread();
sw.Start();
for (var i = 0; i < count; i++)
{
    var result = api.Register(requests[i]);
    if (!result.Success) throw new InvalidDataException(result.Error!.Message);
    registrations[i] = result.Value!;
}
sw.Stop();
allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
var retained = GC.GetTotalMemory(true) - before;
if (api.GetPublished().Value!.Count != count || registrations.Any(r => !r.IsPublished)) return 3;
foreach (var entry in registrations) entry.Dispose();
if (api.GetPublished().Value!.Count != 0) return 4;
GC.KeepAlive(requests);
Console.WriteLine(JsonSerializer.Serialize(new { version, count, bytes, retained, allocated, milliseconds = sw.Elapsed.TotalMilliseconds }));
return 0;
```
