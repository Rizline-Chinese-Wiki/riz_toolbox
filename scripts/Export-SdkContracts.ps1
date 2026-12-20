#requires -Version 7.2
# Read the shipped compiler reference, without loading or executing any game or mod DLL.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkDirectory)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $SdkDirectory).Path
$manifest=Get-Content -LiteralPath "$dir/sdk-manifest.json" -Raw | ConvertFrom-Json
if ($manifest.sdkContractVersion -cnotmatch '^\d+\.\d+\.\d+\z' -or
    $manifest.package -cne "RizToolbox.Sdk.$($manifest.sdkContractVersion).nupkg") {throw 'Unexpected SDK identity.'}
$package=Join-Path $dir $manifest.package
$hash=(Get-FileHash -LiteralPath $package).Hash.ToLowerInvariant()
if ($manifest.sha256 -cne $hash) { throw 'SDK content does not match the manifest.' }

$declarations=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$interfaces=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$archive=[IO.Compression.ZipFile]::OpenRead($package)
$buffer=[IO.MemoryStream]::new()
try {
    $dll=$archive.GetEntry('ref/net6.0/RizToolbox.Sdk.dll')
    if (!$dll -or $dll.Length -gt 16MB) {throw 'Missing or oversized SDK reference.'}
    $stream=$dll.Open()
    try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
} finally { $archive.Dispose() }
$buffer.Position=0
$pe=[Reflection.PortableExecutable.PEReader]::new($buffer)
try {
    $r=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $assembly=$r.GetAssemblyDefinition()
    if ($r.GetString($assembly.Name) -cne 'RizToolbox.Sdk' -or $assembly.Version.ToString() -cne $manifest.assemblyVersion) {
        throw 'Reference assembly identity mismatch.'
    }
    $identity=[Reflection.AssemblyName]::new()
    $identity.Name=$r.GetString($assembly.Name)
    $identity.Version=$assembly.Version
    $identity.CultureName=$r.GetString($assembly.Culture)
    if (!$assembly.PublicKey.IsNil) { $identity.SetPublicKey($r.GetBlobBytes($assembly.PublicKey)) }
    else { $identity.SetPublicKeyToken([byte[]]@()) }
    foreach ($handle in $r.TypeDefinitions) {
        $t=$r.GetTypeDefinition($handle)
        if (($t.Attributes -band [Reflection.TypeAttributes]::VisibilityMask) -ne [Reflection.TypeAttributes]::Public) {continue}
        $fullName=$r.GetString($t.Namespace)+'.'+$r.GetString($t.Name)
        if ($t.Attributes -band [Reflection.TypeAttributes]::Interface) {
            $members=@(foreach ($methodHandle in $t.GetMethods()) {
                $method=$r.GetMethodDefinition($methodHandle)
                if (($method.Attributes -band [Reflection.MethodAttributes]::MemberAccessMask) -ne [Reflection.MethodAttributes]::Public) {continue}
                $name=$r.GetString($method.Name)
                if ($method.Attributes -band [Reflection.MethodAttributes]::SpecialName) {
                    if ($name.StartsWith('get_')) { $name.Substring(4) }
                    continue
                }
                $argsList=@(foreach ($parameterHandle in $method.GetParameters()) {
                    $parameter=$r.GetParameter($parameterHandle)
                    if ($parameter.SequenceNumber -gt 0) { $r.GetString($parameter.Name) }
                })
                $name+'('+($argsList -join ', ')+')'
            })
            $interfaces.Add($fullName,$members)
        }
        foreach ($fieldHandle in $t.GetFields()) {
            $field=$r.GetFieldDefinition($fieldHandle)
            if (!($field.Attributes -band [Reflection.FieldAttributes]::Literal) -or
                ($field.Attributes -band [Reflection.FieldAttributes]::FieldAccessMask) -ne [Reflection.FieldAttributes]::Public) {continue}
            $constant=$r.GetConstant($field.GetDefaultValue())
            if ($constant.TypeCode -ne [Reflection.Metadata.ConstantTypeCode]::String) {continue}
            $value=[Text.Encoding]::Unicode.GetString($r.GetBlobBytes($constant.Value))
            # Include singular declarations such as BackgroundPlayCapability.Id.
            if ($value.StartsWith('riz.',[StringComparison]::Ordinal)) {
                $declarations.Add($value,$fullName+'.'+$r.GetString($field.Name))
            }
        }
    }
} finally { $pe.Dispose(); $buffer.Dispose() }

$guidePath=Join-Path $PSScriptRoot '../src/RizToolbox.Sdk/CapabilityGuide.json'
$catalog=Get-Content -LiteralPath $guidePath -Raw -Encoding utf8 | ConvertFrom-Json
if ($catalog.schema -ne 1 -or $catalog.target -cne 'steam-27110683') {throw 'Unexpected capability guide target.'}
$guide=$catalog.capabilities
$guideHash=(Get-FileHash -LiteralPath $guidePath).Hash.ToLowerInvariant()
$rows=@(foreach ($entry in $guide) {
    $id=$entry.id
    if (!$declarations.ContainsKey($id) -or !$entry.area -or !$entry.usage -or !$entry.limit) { throw "Unexpected or incomplete capability $id." }
    if (!$entry.provider -or !$entry.source -or !$entry.scenes -or !$entry.recovery -or
        $entry.mode -cnotin 'Runtime','Developer','Experimental','LocalPlay','Reserved' -or
        $entry.score -cnotin 'Neutral','Conditional','Isolated','Unknown' -or
        ($entry.mode -ceq 'Reserved') -ne ($id -ceq 'riz.practice') -or
        ($entry.mode -ceq 'Reserved') -ne ($entry.access.Count -eq 0) -or
        @($entry.access | Where-Object {$_ -cnotin 'Read','Observe','Execute','Modify'}).Count -gt 0 -or
        @($entry.access | Sort-Object -Unique).Count -ne $entry.access.Count) {throw "Invalid support entry $id."}
    $type=if ($entry.service) { "RizToolbox.Sdk.$($entry.service)" }
    if ((!$type -and $id -cne 'riz.practice') -or ($type -and !$interfaces.ContainsKey($type))) {throw "Missing public service for $id."}
    [pscustomobject][ordered]@{
        id=$id;declaration=$declarations[$id];service=$type;area=$entry.area;usage=$entry.usage;limit=$entry.limit
        provider=$entry.provider;source=$entry.source;scenes=$entry.scenes;access=@($entry.access)
        score=$entry.score;mode=$entry.mode;recovery=$entry.recovery;verification='Declared'
        contextMember=$entry.context
        modExample=if ($entry.context) { 'ctx.'+$entry.context } elseif ($type) { 'ctx.Optional<'+$entry.service+'>('+$declarations[$id].Substring('RizToolbox.Sdk.'.Length)+')' }
        example=if ($type) { 'context.GetService<'+$entry.service+'>('+$declarations[$id].Substring('RizToolbox.Sdk.'.Length)+')' }
        members=if ($type) { ,$interfaces[$type] } else { ,@() }
    }
    $null=$declarations.Remove($id)
})
if ($declarations.Count) {throw "Missing SDK guide rows for $($declarations.Keys -join ', ')."}
$inventory=[ordered]@{
    schemaVersion=2;sdkVersion=$manifest.sdkContractVersion;packageSha256=$hash
    assemblyIdentity=$identity.FullName;guideSha256=$guideHash;target=$catalog.target
    runtimeAvailabilityMustBeQueried=$true;capabilities=$rows;publicInterfaces=@($interfaces.Keys|Sort-Object -CaseSensitive)
}
$inventory | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$dir/sdk-contracts.json" -Encoding utf8
$lines=@(
    "# RizToolbox SDK $($manifest.sdkContractVersion) 能力索引"
    ''
    "此引用包声明了 $($rows.Count) 项能力和 $($interfaces.Count) 个公共接口。运行时请查询目标游戏中的服务，核对当前场景、操作与可用原因。"
    ''
    '使用 RizMod 的作者只需在 plugin.json 中声明能力。在 OnEnable 中通过 ctx.Optional<T>(id) 或强类型属性获取服务。以下为 IPluginContext 查询示例，重新启用后需再次获取。'
    ''
    '~~~csharp'
    'var lookup = context.GetService<IGameSettingsChangeService>(GameSettingsCapabilityIds.Changes);'
    'if (lookup.Available && lookup.Service is { } service)'
    '    context.Log.Log(LogLevel.Info, $"Settings ready = {service.GetSnapshot().Success}");'
    '~~~'
    ''
    '普通模组通过 ModContext 的 ctx 属性读取已声明的必需服务。可选服务请用 ctx.Optional 并检查 Available。下表还列出 IPluginContext 的查询方式。一个接口可能对应多项能力，实际开放的操作请查询宿主。'
    foreach ($group in ($rows|Group-Object area)) {
        ''
        "## $($group.Name)"
        ''
        '| 能力 ID | ModContext | IPluginContext | 用途 | 条件和限制 |'
        '| --- | --- | --- | --- | --- |'
        foreach ($row in $group.Group) {
            $short=if ($row.example) {[char]96+$row.example+[char]96} else {'未提供'}
            $accessor=if ($row.modExample) {[char]96+$row.modExample+[char]96} else {'未提供'}
            '| '+$row.id+' | '+$accessor+' | '+$short+' | '+$row.usage+' | '+$row.limit+' |'
        }
    }
    ''
    "## $($catalog.target) 能力与使用条件"
    ''
    '静态表仅描述 SDK 契约。运行时请查看 F10 能力页或 Get-RizCapabilities.ps1 的实际状态。'
    'LocalPlay 表示浏览可用，开局需要带保护的本地游玩包。Developer 仅在开发模式提供。Experimental 需要额外适配条件。Reserved 尚无服务。'
    '成绩影响仅针对该服务。Neutral 表示无直接改动，Conditional 需逐项核实，Isolated 需要独立游玩，Unknown 缺少证据。任何一项都不能代替成绩隔离检查。'
    ''
    '| 能力 ID | 提供模块 | 游戏或框架入口 | 适用范围 | 操作 | 模式 | 成绩影响 | 恢复或重新获取 |'
    '| --- | --- | --- | --- | --- | --- | --- | --- |'
    foreach ($row in $rows) {
        '| '+$row.id+' | '+$row.provider+' | '+$row.source+' | '+$row.scenes+' | '+($row.access -join '、')+' | '+$row.mode+' | '+$row.score+' | '+$row.recovery+' |'
    }
    ''
    '## 接口成员'

    ''
    '以下列出各接口自身声明的公共方法和属性。'
    foreach ($name in $inventory.publicInterfaces) {
        ''
        '### '+$name.Substring('RizToolbox.Sdk.'.Length).Replace([char]96,[char]32)
        ''
        foreach ($member in $interfaces[$name]) {'- '+$member}
    }
)
$lines | Set-Content -LiteralPath "$dir/API.md" -Encoding utf8
