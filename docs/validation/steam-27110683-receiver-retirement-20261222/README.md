# LOCAL 离场时的协程检查

Steam 27110683，框架 0.4.0，SDK 1.8.0。基线为 `1ae052eed0ebc94ee6c6de59914b17689398e0a3`。完整指纹、两局事件顺序及计时见 [results.json](results.json)。

## 改动和适用范围

离场时直接核对两个已保留的接收对象，避免每次都创建两份状态副本。逐项查找取消记录、父协程和最终节点，发现第二个匹配立即拒绝。仍要求对象身份、节点代次、启动顺序和清理状态符合原有条件。内联清理证明不足时继续保留观察者。

## 隔离游戏实测

- 安装前备份 269 个文件。LOCAL 只更新 Adapter 与 Loader，保留 9 项模组选择和 4 个曲目文件。226 个安装文件校验一致，需修复 0 个。
- Standard 模式下用探针游玩两局 Tide Signal EASY。各局第一次 Miss 都触发暂停，原版暂停页的练习提示分别对应状态版本 13 和 23。继续后进入各自的本地结算，第一局直接重试，第二局回到选曲页。进程正常退出，探针已撤下。
- 两次结算均由 LOCAL 接管，原版结算调用 0 次。471 条官方成绩的摘要保持一致。此次没有人工击打、手柄或像素检查，也没有覆盖官方结算画面。
- 第一局与第二局清理观察者时，当前线程分配量分别从 46,625,056 和 46,621,312 字节降为 44,419,104 和 44,415,360 字节。菜单与全局状态清理从 29,642,448 和 29,641,048 字节降为 28,219,648 和 28,218,312 字节。对照见[上一批实测](../steam-27110683-practice-pause-20261222/)。
- 本次重试到游玩耗时 9.99 秒，上批为 9.55 秒。观察者清理分别耗时 933 和 880 毫秒。两次采样不足以证明耗时改善，仍有超过 100 毫秒的维护步骤。本次未验收稳态帧耗时。

## 定向验证

Release 解决方案 0 错误、87 警告。音频和内容 1148 项、运行时 416 项、游玩 309 项、界面与输入 169 项通过。Creator 产物独立编译 13 个示例，另有 7 个不匹配样本按预期拒绝。练习、快捷键和实时信息分别完成 20 轮受控测试。安装器另做双尺寸布局检查，本批未重跑完整安装矩阵。

## 单独测量托管分配

用 .NET 8 Release 关闭分层编译，预热各 100 次，取当前线程分配字节数。每行只测一次判断，不包含生成游戏对象或收集账本的开销。

| 检查内容 | 调用次数 | 改前 B/次 | 改后 B/次 |
| --- | ---: | ---: | ---: |
| 两个接收对象 | 20000 | 448 | 0 |
| 1 个观察者 | 10000 | 832 | 32 |
| 8 个观察者 | 4000 | 5032 | 32 |
| 32 个观察者 | 1000 | 19432 | 32 |

可在仓库外分别建立两个空目录，将 [Measure.cs.txt](Measure.cs.txt) 复制为各自的 `Program.cs`，并保存以下 `Measure.csproj`。基线目录和本次目录分别引用对应版本源码的绝对路径，避免混用编译输出。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>
    <AssemblyName>RizToolbox.AudioContent.Tests</AssemblyName>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <DefineConstants Condition="'$(Updated)' == 'true'">UPDATED</DefineConstants>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$(SourceRoot)/src/RizToolbox.Adapter/RizToolbox.Adapter.csproj" /></ItemGroup>
</Project>
```

```powershell
$env:DOTNET_TieredCompilation = '0'
# 在基线测量目录执行
dotnet run --project Measure.csproj -c Release -p:Updated=false -p:SourceRoot="$baseline"
# 在本次测量目录执行
dotnet run --project Measure.csproj -c Release -p:Updated=true -p:SourceRoot="$current"
```

32 个观察者的 1000 次判断从 56.71 毫秒变为 56.50 毫秒。该测量只用于定位分配来源。
