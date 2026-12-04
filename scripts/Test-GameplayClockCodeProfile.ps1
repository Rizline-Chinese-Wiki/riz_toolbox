#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Mapped')]
param(
    [Parameter(Mandatory, ParameterSetName='Mapped')][string]$SourceSnapshotManifest,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory, ParameterSetName='ReadOnly')][string]$ReadOnlyGameAssemblyPath,
    [Parameter(ParameterSetName='Mapped')][string]$GameAssemblyPath='D:/SteamLibrary/steamapps/common/Rizline/GameAssembly.dll',
    [Parameter(ParameterSetName='Mapped')][string]$DobbyPath='C:/Users/71957/Desktop/riz_toolbox/.tools/bepinex-789/BepInEx/core/dobby.dll',
    [Parameter(ParameterSetName='Mapped')][string]$HelperPath='D:/riz-build-cache-next/single-return-managed-native-r4-20261030/RizToolbox.SingleReturn.Prototype.dll'
)
. (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')

$ErrorActionPreference='Stop';$PSNativeCommandUseErrorActionPreference=$false
$inputPaths = if ($PSCmdlet.ParameterSetName -eq 'ReadOnly') {
    @($ReadOnlyGameAssemblyPath, $OutputDirectory)
} else {
    @($SourceSnapshotManifest, $OutputDirectory, $GameAssemblyPath, $DobbyPath, $HelperPath)
}
foreach($path in $inputPaths){if(-not [IO.Path]::IsPathFullyQualified($path)){throw 'Absolute paths required.'}}
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $output){throw 'Preserve previous runs; use a fresh output directory.'}
function Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function WriteJson([object]$Value,[string]$Path){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 15),[Text.UTF8Encoding]::new($false))}

function Test-ReadOnlyClockImage([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $fingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()
        $stream.Position = 0
        $methods = @(
            'InLevel.ProgressControl.Update'
            'InLevel.ProgressControl.RealTimeToChartTime'
            'InLevel.ProgressControl.ChartTimeToRealTime'
            'InLevel.Chart.get_ChartDelay'
            'Pigeon.MUGToolkit.Core.MUGMusicPlayer.GetTime'
        )
        # Four functions have x64 runtime-function entries. ChartDelay is a leaf
        # that ends at RET before its INT3 padding. Ranges exclude alignment bytes.
        $profile = switch ($fingerprint) {
            '853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79' {
                @{
                    Build = 25977441
                    Bodies = @(
                        ,(0x400FE0, 0x40169D, '3cc33d9389899e95ddcf95ebbcf174f9bfeb66ace51aa9333ea7a9cfd9519a04')
                        ,(0x400C80, 0x400EE9, 'b58a439a8db9b4307df558b4f8bbbe5574fe769510d67a17fd34e3973bca067c')
                        ,(0x400400, 0x400665, '173e6ef392a88782646bcecd1216f5bac4ad390bfff3a531e4c0b744f969ed90')
                        ,(0x3E5670, 0x3E5681, '60cf1bf5744eb87be3980ca306a99775d73cd8d8d26f58e318c09c79b3c725bf')
                        ,(0x3FBB10, 0x3FBD82, '1fc5755ba80e8117a707e27a4fb269a2277b012465caad5b73506ded44f60b33')
                    )
                    DirectCalls = @(0x401218, 0x4012A7)
                }
            }
            '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba' {
                @{
                    Build = 27110683
                    Bodies = @(
                        ,(0x401110, 0x4017CD, 'd65ee7a1c4e6ec56a41dd9c91c1fc0a8705642fb7ed4e70e487e0d273baa8111')
                        ,(0x400DB0, 0x401019, '870caa326a5e90b12f75ff462ed375e32cbc753f39971cba6f03a69874a32e61')
                        ,(0x400530, 0x400795, '3ed9569ad3343fca3c21ee863a0a6d008f3ebdbc3b364c0583d5d61138904d57')
                        ,(0x3E57A0, 0x3E57B1, '3470a3aed7bff5b65c9a00faa9acbea6b2bceca4eca67f405bed411364ab240f')
                        ,(0x3FBC40, 0x3FBEB2, 'baaa810d6f73e1c6c31535bf5f7a9d7af6eae87245f5f5952c1a4578c5383b1f')
                    )
                    DirectCalls = @(0x401348, 0x4013D7)
                }
            }
            default { throw "Unsupported clock image SHA-256: $fingerprint" }
        }

        $pe = [Reflection.PortableExecutable.PEReader]::new(
            $stream, [Reflection.PortableExecutable.PEStreamOptions]::LeaveOpen)
        try {
            $headers = $pe.PEHeaders
            if ($headers.CoffHeader.Machine -ne 'Amd64' -or $headers.PEHeader.Magic -ne 'PE32Plus') {
                throw 'Read-only clock evidence requires an AMD64 PE image.'
            }
            $directory = $headers.PEHeader.ExceptionTableDirectory
            if ($directory.Size -eq 0 -or $directory.Size % 12 -ne 0) {
                throw 'Invalid AMD64 runtime-function directory.'
            }
            $table = $pe.GetSectionData($directory.RelativeVirtualAddress).GetReader(0, $directory.Size)
            $ends = @{}
            while ($table.RemainingBytes -gt 0) {
                $begin = $table.ReadInt32()
                $ends[$begin] = $table.ReadInt32()
                $null = $table.ReadInt32()
            }

            $bodies = for ($i = 0; $i -lt $methods.Count; $i++) {
                $name = $methods[$i]
                $start, $end, $expectedHash = $profile.Bodies[$i]
                $length = $end - $start
                $sectionIndex = $headers.GetContainingSectionIndex($start)
                if ($sectionIndex -lt 0 -or $headers.GetContainingSectionIndex($end - 1) -ne $sectionIndex -or
                    -not ($headers.SectionHeaders[$sectionIndex].SectionCharacteristics -band
                        [Reflection.PortableExecutable.SectionCharacteristics]::MemExecute)) {
                    throw "Clock body is outside a single executable PE section: $name"
                }
                $section = $pe.GetSectionData($start)
                [byte[]]$bytes = $section.GetContent(0, $length)
                $actualHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
                if ($actualHash -cne $expectedHash) { throw "Clock body SHA-256 differs: $name" }

                $boundary = 'exception-directory'
                if ($name -ceq 'InLevel.Chart.get_ChartDelay') {
                    $boundary = 'leaf-ret'
                    if ($ends.ContainsKey($start) -or $bytes[-1] -ne 0xC3 -or
                        @($section.GetContent($length, 15) | Where-Object { $_ -ne 0xCC }).Count -ne 0) {
                        throw "Clock leaf boundary differs: $name"
                    }
                } elseif ($ends[$start] -ne $end) {
                    throw "Clock runtime-function boundary differs: $name"
                }
                [ordered]@{ method = $name; startRva = $start; endRva = $end; bytes = $length
                    sha256 = $actualHash; boundary = $boundary }
            }

            $callees = @($bodies[4], $bodies[1])
            $calls = for ($i = 0; $i -lt $callees.Count; $i++) {
                $site = $profile.DirectCalls[$i]
                if ($site -lt $bodies[0].startRva -or $site + 5 -gt $bodies[0].endRva) {
                    throw 'The direct call site exceeds ProgressControl.Update.'
                }
                $callee = $callees[$i]
                [byte[]]$instruction = $pe.GetSectionData($site).GetContent(0, 5)
                $target = $site + 5 + [BitConverter]::ToInt32($instruction, 1)
                if ($instruction[0] -ne 0xE8 -or $target -ne $callee.startRva) {
                    throw "Unexpected ProgressControl.Update direct call target: $($callee.method)"
                }
                [ordered]@{ instructionRva = $site; targetRva = $target; callee = $callee.method }
            }

            [ordered]@{ kind = 'read-only-clock-profile-checks'; passed = $true; build = $profile.Build
                checks = 1 + $bodies.Count + $calls.Count
                input = [ordered]@{ path = $Path; sha256 = $fingerprint }
                bodies = $bodies; directCalls = $calls
                gameExecuted = $false; mappedPinnedImage = $false; productionAdmissionVerified = $false }
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
}

if ($PSCmdlet.ParameterSetName -eq 'ReadOnly') {
    $readOnlyResult = Test-ReadOnlyClockImage -Path $ReadOnlyGameAssemblyPath
    $null = New-Item -ItemType Directory -Path $output
    WriteJson $readOnlyResult (Join-Path $output 'test-result.json')
    Write-Output "Read-only clock profile for build $($readOnlyResult.build): $($readOnlyResult.checks) checks passed."
    return
}
$proof=Get-Content -LiteralPath $SourceSnapshotManifest -Raw|ConvertFrom-Json
if($proof.kind -ne 'active-retirement-snapshot-checks' -or $proof.passed -ne $true){throw 'A successful actual current source snapshot is required.'}
$root=Join-Path (Split-Path -Parent $SourceSnapshotManifest) 'source-snapshot'
$pins=@{ $GameAssemblyPath='853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79';
    $DobbyPath='8015de7d867245a1095d13947a63763878e4cf5fd3d3089b63cc39200b055ded';
    $HelperPath='90b6133cf6ecd98dd00cd34472d81cd91493419ea4cb06b0aa59ffb0f7f0b355' }
foreach($path in $pins.Keys){if((Hash $path) -ne $pins[$path]){throw "Pinned native input differs: $path"}}
$null=New-Item -ItemType Directory -Path $output
$result=[ordered]@{kind='mapped-clock-broker-profile-checks';passed=$false;buildExitCode=$null;checks=0;modes=@();failure=$null
    sourceProof=[ordered]@{path=$SourceSnapshotManifest;sha256=Hash $SourceSnapshotManifest};sources=@();inputs=@();artifacts=@()
    script=[ordered]@{path=$PSCommandPath;sha256=Hash $PSCommandPath}
    mappedPinnedImage=$true;gameExecuted=$false;gameDllMainExecuted=$false;installed=$false;productionAdmissionVerified=$false}
try{
    $result.inputs=@($pins.Keys|ForEach-Object{[ordered]@{path=$_;sha256=Hash $_}})
    foreach($row in $proof.snapshotFiles){
        if((Hash $row.path) -ne $row.sha256){throw "Frozen input changed: $($row.path)"}
        $destination=Join-Path $output ('source/'+[IO.Path]::GetRelativePath($root,$row.path))
        $null=New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force
        Copy-Item -LiteralPath $row.path -Destination $destination
        if((Hash $destination) -ne $row.sha256){throw 'A copied source differs.'}
        $result.sources+=,[ordered]@{path=$destination;sha256=$row.sha256}
    }
    WriteJson $result.sources (Join-Path $output 'source-before.json')
    $image=Join-Path $output 'OwnedClockImage.dll';Copy-Item -LiteralPath $GameAssemblyPath -Destination $image
    if((Hash $image) -ne $pins[$GameAssemblyPath]){throw 'The isolated image copy differs.'}
    $config=Join-Path $output 'NuGet.Config'
    [IO.File]::WriteAllText($config,'<configuration><packageSources><clear/></packageSources></configuration>')
    $project=Join-Path $output 'source/tests/RizToolbox.Gameplay.Tests/RizToolbox.Gameplay.Tests.csproj'
    $buildLog=Join-Path $output 'build.log'
    & (Get-RizDotnetPath) build $project -c Release --configfile $config -p:UseSharedCompilation=false --nologo -v:minimal 2>&1|Out-File -LiteralPath $buildLog
    $result.buildExitCode=$LASTEXITCODE
    if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $buildLog -Tail 12;throw 'Actual mapped-profile fixture build failed.'}
    $assembly=Join-Path (Split-Path -Parent $project) 'bin/Release/net8.0/RizToolbox.Gameplay.Tests.dll'
    foreach($mode in @('unhooked','normal','head','tail','consumer','original')){
        $arguments=if($mode -eq 'unhooked'){@('--mapped-clock-code-checks',$image)}else{@('--mapped-clock-hook-checks',$image,$DobbyPath,$HelperPath,$mode)}
        $log=Join-Path $output ($mode+'.log')
        & (Get-RizDotnetPath) $assembly @arguments 2>&1|Out-File -LiteralPath $log
        $exitCode=$LASTEXITCODE;$body=[IO.File]::ReadAllText($log)
        $row=[ordered]@{mode=$mode;exitCode=$exitCode;checks=0;log=[ordered]@{path=$log;sha256=Hash $log}}
        $result.modes+=,$row
        if($exitCode -ne 0){Get-Content -LiteralPath $log -Tail 10;throw "Actual mapped-profile $mode process failed."}
        if($mode -eq 'unhooked'){
            if($body -notmatch '7/7 mapped clock code checks passed'){throw 'The mapped source result has no exact passing summary.'}
            $row.checks=7
        }else{
            $actual=$body.Trim()|ConvertFrom-Json
            if($actual.passed -ne $true -or $actual.mode -cne $mode -or $actual.originalCalls -ne 0 -or $actual.gameCodeExecuted -ne $false -or $actual.dllMainExecuted -ne $false){throw 'Unexpected actual mapped hook proof.'}
            $row.checks=$actual.checks
        }
        $result.checks+=$row.checks;Write-Output "$mode`: $($row.checks) checks passed."
    }
    foreach($row in @($result.sources)+@($result.inputs)+@($result.script)){if((Hash $row.path) -ne $row.sha256){throw "A declared input changed: $($row.path)"}}
    $result.passed=$true
}catch{$result.failure=$_.Exception.Message;throw}
finally{
    $artifactFiles=@(Get-ChildItem -LiteralPath $output -File|Where-Object Name -ne 'test-result.json')
    $binaryDirectory=Join-Path $output 'source/tests/RizToolbox.Gameplay.Tests/bin/Release/net8.0'
    if(Test-Path -LiteralPath $binaryDirectory){$artifactFiles+=@(Get-ChildItem -LiteralPath $binaryDirectory -File -Recurse)}
    $result.artifacts=@($artifactFiles|ForEach-Object{[ordered]@{path=$_.FullName;sha256=Hash $_.FullName;bytes=$_.Length}})
    WriteJson $result (Join-Path $output 'test-result.json')
}
Write-Output "Actual mapped clock profile: $($result.modes.Count) processes/$($result.checks) checks; no game methods or DllMain executed."
