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

$guide=Import-Csv -LiteralPath "$PSScriptRoot/SdkCapabilityGuide.csv" -Encoding utf8
$rows=@(foreach ($entry in $guide) {
    $id=$entry.id
    if (!$declarations.ContainsKey($id) -or !$entry.area -or !$entry.usage -or !$entry.limit) { throw "Unexpected or incomplete capability $id." }
    $type=if ($entry.service) { "RizToolbox.Sdk.$($entry.service)" }
    if ((!$type -and $id -cne 'riz.practice') -or ($type -and !$interfaces.ContainsKey($type))) {throw "Missing public service for $id."}
    [pscustomobject][ordered]@{
        id=$id;declaration=$declarations[$id];service=$type;area=$entry.area;usage=$entry.usage;limit=$entry.limit
        example=if ($type) { 'context.GetService<'+$entry.service+'>('+$declarations[$id].Substring('RizToolbox.Sdk.'.Length)+')' }
        members=if ($type) { ,$interfaces[$type] } else { ,@() }
    }
    $null=$declarations.Remove($id)
})
if ($declarations.Count) {throw "Missing SDK guide rows for $($declarations.Keys -join ', ')."}
$inventory=[ordered]@{
    schemaVersion=2;sdkVersion=$manifest.sdkContractVersion;packageSha256=$hash
    assemblyIdentity=$identity.FullName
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
    '使用下表的表达式前，请引入 RizToolbox.Sdk 命名空间。一个接口可能对应多项能力，方法名和形参仅供检索，实际开放的操作请查询宿主。完整类型签名与注释可在 IDE 中查看。'
    foreach ($group in ($rows|Group-Object area)) {
        ''
        "## $($group.Name)"
        ''
        '| 能力 ID | 获取服务的 C# 表达式 | 用途 | 条件和限制 |'
        '| --- | --- | --- | --- |'
        foreach ($row in $group.Group) {
            $short=if ($row.example) {[char]96+$row.example+[char]96} else {'未提供'}
            '| '+$row.id+' | '+$short+' | '+$row.usage+' | '+$row.limit+' |'
        }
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
