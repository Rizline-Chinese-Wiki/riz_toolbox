#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][ValidateNotNullOrEmpty()][string]$Project,
    [ValidatePattern('^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$')][string]$Id,
    [ValidateSet('riz-plugin','riz-song')][string]$Template='riz-plugin',
    [string]$GameDirectory,
    [string]$OutputDirectory,
    [string]$RestoreDirectory,
    [switch]$CreateOnly,
    [switch]$BuildOnly,
    [string]$Receipt
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$kit=$PSScriptRoot
if (($CreateOnly -and ($BuildOnly -or $GameDirectory -or $OutputDirectory -or $Receipt)) -or ($BuildOnly -and ($GameDirectory -or $OutputDirectory))) {
    throw 'Select just one operation for this project.'
}
function Write-BuildReceipt([string]$Payload,$Archive) {
    if (!$Receipt) { return }
    $file=[IO.File]::Open($Receipt, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $json=ConvertTo-Json -Compress -InputObject @{Payload=$Payload;Archive=$Archive}
        $file.Write([Text.Encoding]::UTF8.GetBytes($json))
    } finally { $file.Dispose() }
}
function Invoke-DotNetTool {
    & dotnet @args | Out-Host
    if ($LASTEXITCODE) { throw "dotnet $($args[0]) failed ($LASTEXITCODE)." }
}
function Assert-OrdinaryPath([string]$Path) {
    for ($p=[IO.Path]::GetFullPath($Path); $p; $p=Split-Path -Parent $p) {
        if (Test-Path -LiteralPath $p) {
            if ((Get-Item -Force -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Linked path refused: $p"
            }
        }
    }
}
function Get-ModFiles([string]$Root) {
    $pending=[Collections.Generic.Stack[string]]::new()
    $pending.Push($Root)
    while ($pending.Count) {
        foreach ($file in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
            if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked payload refused: $file" }
            if ($file.PSIsContainer) { $pending.Push($file.FullName); continue }
            $file
        }
    }
}
function Assert-CompiledEntryType([string]$AssemblyPath,[string]$EntryType) {
    # The template requires a top-level type. Read its definition without loading the mod.
    $stream=[IO.File]::OpenRead($AssemblyPath)
    try {
        $pe=[System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            foreach ($handle in $metadata.TypeDefinitions) {
                $type=$metadata.GetTypeDefinition($handle)
                if (!$type.GetDeclaringType().IsNil) { continue }
                $fullName=$metadata.GetString($type.Namespace)+'.'+$metadata.GetString($type.Name)
                if (!$fullName.Equals($EntryType,[StringComparison]::Ordinal)) { continue }
                if (($type.Attributes -band [Reflection.TypeAttributes]::VisibilityMask) -ne [Reflection.TypeAttributes]::Public -or
                    ($type.Attributes -band [Reflection.TypeAttributes]::Abstract)) {
                    throw "Entry type '$EntryType' must be a public, non-abstract class."
                }
                # Only reject conclusive metadata mismatches. The host resolves inheritance and interfaces.
                if ($type.BaseType.Kind -eq [Reflection.Metadata.HandleKind]::TypeReference) {
                    $baseType=$metadata.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$type.BaseType)
                    if ($metadata.GetString($baseType.Namespace) -ceq 'System') {
                        $baseName=$metadata.GetString($baseType.Name)
                        if ($baseName -cin 'ValueType','Enum') {
                            throw "Entry type '$EntryType' is a value type. Use a class derived from RizMod or implementing IRizPlugin."
                        }
                        if ($baseName -ceq 'Object' -and $type.GetInterfaceImplementations().Count -eq 0) {
                            throw "Entry type '$EntryType' must derive from RizMod or implement IRizPlugin."
                        }
                    }
                }
                foreach ($methodHandle in $type.GetMethods()) {
                    $method=$metadata.GetMethodDefinition($methodHandle)
                    if ($metadata.GetString($method.Name) -cne '.ctor' -or
                        ($method.Attributes -band [Reflection.MethodAttributes]::MemberAccessMask) -ne [Reflection.MethodAttributes]::Public -or
                        ($method.Attributes -band [Reflection.MethodAttributes]::Static)) { continue }
                    # Parameter rows are optional and can include the return value. Read the signature count.
                    $signature=$metadata.GetBlobReader($method.Signature)
                    $header=$signature.ReadSignatureHeader()
                    if ($header.IsInstance -and !$header.IsGeneric -and $signature.ReadCompressedInteger() -eq 0) { return }
                }
                throw "Entry type '$EntryType' must have a public parameterless constructor."
            }
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
    throw "Missing entry type '$EntryType' in $([IO.Path]::GetFileName($AssemblyPath)). Check the namespace and class name in Plugin.cs against plugin.json, including case."
}

$projectDir=[IO.Path]::TrimEndingDirectorySeparator($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Project))
$name=Split-Path -Leaf $projectDir
if ($name -cnotmatch '^[a-zA-Z_][a-zA-Z0-9_]{0,62}$') { throw 'Use a simple C# project folder name, for example MyPlugin.' }
$projectFile=Join-Path $projectDir "$name.csproj"
$config=Join-Path $kit 'NuGet.Config'
$sdk=Get-Content -LiteralPath "$kit/sdk/sdk-manifest.json" -Raw | ConvertFrom-Json
if ($sdk.sdkContractVersion -cne '1.8.0' -or $sdk.package -cne 'RizToolbox.Sdk.1.8.0.nupkg' -or
    (Get-FileHash -LiteralPath "$kit/sdk/$($sdk.package)").Hash -ine $sdk.sha256) { throw 'The SDK feed does not match this kit.' }
Assert-OrdinaryPath $projectDir
if (!(Test-Path -LiteralPath $projectFile -PathType Leaf)) {
    if (!$Id) { throw 'Specify -Id to create a project.' }
    if ((Test-Path -LiteralPath $projectDir) -and @(Get-ChildItem -LiteralPath $projectDir -Force).Count) {
        throw 'Create projects in a new or empty folder. No files were overwritten.'
    }
    $hive=Join-Path ([IO.Path]::GetTempPath()) "riz-template-$([guid]::NewGuid().ToString('N'))"
    Invoke-DotNetTool new install "$kit/templates/$Template" --debug:custom-hive $hive
    Invoke-DotNetTool new $Template --name $name --PluginId $Id --output $projectDir --debug:custom-hive $hive
}
$manifest=Get-Content -LiteralPath "$projectDir/plugin.json" -Raw | ConvertFrom-Json
if ($manifest.id -cnotmatch '^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$' -or ($Id -and $manifest.id -cne $Id) -or
    $manifest.entryAssembly -cne "$name.dll" -or $manifest.entryType -cne "$name.Plugin") {
    throw 'Project name, entry point and plugin ID must match the template manifest.'
}
$Id=$manifest.id
if ($CreateOnly) {return}
# Share reference packs across projects, but isolate previews of the same SDK version.
# Keep this location in sync with Creator's BepInEx observer builds.
$restoreRoot=if ($RestoreDirectory) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RestoreDirectory)
} elseif ($env:RIZ_CREATOR_CACHE) {
    if (![IO.Path]::IsPathFullyQualified($env:RIZ_CREATOR_CACHE)) { throw 'RIZ_CREATOR_CACHE must be an absolute path.' }
    [IO.Path]::GetFullPath($env:RIZ_CREATOR_CACHE)
} else {
    $local=[Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    if (![IO.Path]::IsPathFullyQualified($local)) { throw 'Set RIZ_CREATOR_CACHE to an absolute path.' }
    Join-Path $local 'RizToolbox/Creator'
}
$packages=Join-Path $restoreRoot "riz-feed-$($sdk.sha256.Substring(0,12).ToLowerInvariant())"
Assert-OrdinaryPath $packages
Invoke-DotNetTool restore $projectFile --configfile $config --packages $packages '-p:NuGetAudit=false' --nologo
$restored=Join-Path $packages "riztoolbox.sdk/$($sdk.sdkContractVersion)/$($sdk.package.ToLowerInvariant())"
if ((Get-FileHash -LiteralPath $restored).Hash -ine $sdk.sha256) {throw 'Restore selected another SDK.'}
$stage=Join-Path $projectDir "obj/riz-stage/$([guid]::NewGuid().ToString('N'))"
$payload=Join-Path $stage $Id
try {
    # Editor replacements can preserve timestamps older than the last obj DLL.
    # Always compile the actual sources for a new deployable payload.
    Invoke-DotNetTool build $projectFile --no-restore --no-incremental -c Release --nologo '-v:q' '-m:1' -o $payload '-p:DebugType=None' '-p:DebugSymbols=false'
} catch {
    # The compiler may create both stage directories before reporting a syntax error.
    # Only remove empty directories for this invocation. Preserve any partial output.
    foreach ($dir in @($payload, $stage)) {
        try {
            Assert-OrdinaryPath $dir
            if ([IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir, $false) }
        } catch {
            Write-Verbose "Keeping build output at $dir"
        }
    }
    throw
}
$built = Get-Content -LiteralPath "$payload/plugin.json" -Raw | ConvertFrom-Json
if ($built.id -cne $Id -or $built.entryAssembly -cne "$name.dll" -or !(Test-Path -LiteralPath "$payload/$name.dll") -or
    (Get-FileHash "$payload/plugin.json").Hash -ne (Get-FileHash "$projectDir/plugin.json").Hash) { throw 'The build output is not the expected plugin.' }
$files=@(Get-ModFiles $payload)
foreach ($file in $files) {
    $relative=[IO.Path]::GetRelativePath($payload,$file.FullName).Replace('\','/')
    if ($relative -cnotin @("$name.dll",'plugin.json') -and $relative -cnotlike 'assets/*') {
        throw "Unexpected payload: $relative. Host and SDK binaries must stay out of a mod."
    }
}
Assert-CompiledEntryType "$payload/$name.dll" $built.entryType
if ($BuildOnly) {Write-BuildReceipt $payload $null;return}
if (!$OutputDirectory) { $OutputDirectory=Join-Path $projectDir 'bin/packages' }
$folder=[IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$stamp=(Get-FileHash -LiteralPath "$payload/$name.dll").Hash.Substring(0,10).ToLowerInvariant()
$destination=Join-Path $folder.FullName "$Id-$stamp.zip"
if (Test-Path -LiteralPath $destination) { $destination=Join-Path $folder.FullName "$Id-$stamp-$([guid]::NewGuid().ToString('N').Substring(0,8)).zip" }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $destination)
Write-BuildReceipt $payload $destination
$deployed=$null
if ($GameDirectory) {
    $game=(Resolve-Path -LiteralPath $GameDirectory).Path
    $mods=Join-Path $game 'BepInEx/RizToolbox/mods'
    Assert-OrdinaryPath $mods
    if (!(Test-Path -LiteralPath "$game/BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll" -PathType Leaf)) { throw 'An installed RizToolbox host is required for deployment.' }
    $deployed=Join-Path $mods $Id
    if (Test-Path -LiteralPath $deployed) { throw "Mod already exists. It was not replaced. Archive: $destination" }
    $null=[IO.Directory]::CreateDirectory($mods)
    $staging=Join-Path (Split-Path -Parent $mods) "stage-$([guid]::NewGuid().ToString('N'))"
    [IO.Compression.ZipFile]::ExtractToDirectory($destination,$staging)
    [IO.Directory]::Move((Join-Path $staging $Id),$deployed)
    [IO.Directory]::Delete($staging)
}
[pscustomobject]@{PluginId=$Id; Project=$projectFile; Archive=$destination; GameDirectory=$deployed; Sdk=$sdk.sdkContractVersion; TargetSteamBuild=27110683}
