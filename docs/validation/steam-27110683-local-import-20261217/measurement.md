# 复测十首歌的音频登记开销

仅使用离线测试工程和主线程调度器。使用相同版本、相同请求和相同数量的文件，分别调用 `RegisterBatch` 和 `RegisterBatchAsync`。这两条路径都使用 `wav.pcm16` v2。对照不使用旧包的计时。

准备一份 PCM16 WAV，单个文件最多 32 MiB。测试目录会创建 10 个副本并在结束时释放。把下方两个文件放进独立目录。把 `$bin` 指向本次构建的 `RizToolbox.AudioContent.Tests.dll` 及其依赖所在目录，`$wav` 指向 WAV。测试不启动游戏。

```powershell
$env:DOTNET_PROCESSOR_COUNT = '1'
dotnet build ./Compare.csproj -p:SnapshotBin="$bin" -c Release -m:1
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($i in 1..5) {
    $order = if ($i % 2) { 'sync', 'async' } else { 'async', 'sync' }
    foreach ($mode in $order) {
        dotnet ./bin/Release/net8.0/Compare.dll $mode $wav
        if ($LASTEXITCODE) { throw 'Measurement failed' }
    }
}
```

每次启动新进程，先复制文件，登记并撤回一份很短的预热音频，再开始计时。每次提交一首，等前一首完成后再提交下一首。两条路径都要求成功登记 10 个条目，释放后曲库为空。任一请求失败时不输出测量结果。

- `mainMs` 累加发起请求及主线程处理发布队列的时间。同步登记一次包含读文件和计算摘要。后台登记一次包含提交及发布两个调用。
- `longestMs` 是单次主线程调用的最大耗时。它不能直接当作游戏帧时间。
- `elapsedMs` 包含后台准备、线程调度与等待时间。离线程序每隔约 1 毫秒检查队列，实际游戏在帧回调中处理任务。
- 不含复制、强制 GC、目录查找、封面、谱面、Unity 上传和开局。文件刚复制完成，可能命中系统缓存。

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
using RizToolbox.Core;
using RizToolbox.Sdk;

if (args.Length != 2 || args[0] is not ("sync" or "async")) return 1;
var mode = args[0];
var input = Path.GetFullPath(args[1]);
var bytes = new FileInfo(input).Length;
const int count = 10;
var type = Assembly.Load("RizToolbox.AudioContent.Tests").GetType("Fixture", true)!;
using var fixture = (IDisposable)Activator.CreateInstance(type, new object?[] { null })!;
using var context = (IDisposable)type.GetMethod("Context")!.Invoke(fixture, new object[]{"sample.measure"})!;
var store = type.GetField("Content")!.GetValue(fixture)!;
var main = (MainThreadDispatcher)type.GetField("Main")!.GetValue(fixture)!;
var directory = (string)type.GetField("Directory")!.GetValue(fixture)!;
var service = (ILocalContentBatchProviderService)store.GetType().GetMethod("BatchForPlugin",
    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(store, new object[]{context})!;
var reader = (ILocalContentProviderService)store.GetType().GetMethod("ForPlugin",
    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(store, new object[]{context})!;
var requests = new LocalContentRequest[count][];
for (var i = 0; i < count; i++)
{
    var name = $"music-{i}.wav";
    File.Copy(input, Path.Combine(directory, name), overwrite: false);
    requests[i] = new LocalContentRequest[] { new($"music-{i}", LocalContentKind.Audio, "wav.pcm16", 2,
        new(ContentFileArea.Package, name) { MaximumBytes = 32 * 1024 * 1024 }) };
}
var costs = new List<double>(2 * count + 5);
var wall = new Stopwatch();
ILocalContentBatchRegistration Register(LocalContentRequest[] request)
{
    var before = Stopwatch.GetTimestamp();
    Result<ILocalContentBatchRegistration> result;
    if (mode == "async")
    {
        var task = service.RegisterBatchAsync(request);
        costs.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
        while (!task.IsCompleted)
        {
            if (wall.Elapsed.TotalSeconds > 60) throw new TimeoutException();
            if (main.PendingCount == 0) { Thread.Sleep(1); continue; }
            before = Stopwatch.GetTimestamp();
            main.Pump();
            costs.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
        }
        result = task.GetAwaiter().GetResult();
    }
    else
    {
        result = service.RegisterBatch(request);
        costs.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
    }
    return result.Success ? result.Value! : throw new InvalidDataException(result.Error!.Message);
}

wall.Start();
Register(new[] { requests[0][0] with { Id = "warm", File = new(ContentFileArea.Package, "tone.wav") } }).Dispose();
wall.Stop();
costs.Clear();
if (reader.GetPublished().Value!.Count != 0) return 2;
var held = new ILocalContentBatchRegistration[count];
GC.GetTotalMemory(true);
wall.Restart();
for (var i = 0; i < count; i++) held[i] = Register(requests[i]);
wall.Stop();
if (reader.GetPublished().Value!.Count != count || held.Any(x => !x.IsPublished) || main.PendingCount != 0) return 3;
foreach (var item in held) item.Dispose();
if (reader.GetPublished().Value!.Count != 0 || costs.Count != (mode == "async" ? 2 * count : count)) return 4;
Console.WriteLine(JsonSerializer.Serialize(new { mode, count, bytes, mainMs = costs.Sum(), longestMs = costs.Max(),
    elapsedMs = wall.Elapsed.TotalMilliseconds, calls = costs.Count, costs }));
return 0;
```
