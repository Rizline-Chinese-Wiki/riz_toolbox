#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$KitDirectory,[Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
$cli=Join-Path (Resolve-Path -LiteralPath $KitDirectory) 'tools/creator/riz.dll'
$Out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if ((Test-Path -LiteralPath $Out) -or !(Test-Path -LiteralPath $cli)) { throw 'Use a new directory and an extracted Creator ZIP.' }
$null=New-Item -ItemType Directory -Path $Out
function Invoke-Author([string[]]$Arguments) {
    & dotnet $cli @Arguments *>> "$Out/build.log"
    if ($LASTEXITCODE) { throw "Creator failed. See $Out/build.log" }
}
function New-Archive([string]$Project,[string]$Name) {
    Invoke-Author @('pack',$Project,'--output',"$Out/dist-$Name")
    $files=@(Get-ChildItem -LiteralPath "$Out/dist-$Name" -Filter '*.zip' -File)
    if ($files.Count -ne 1) {throw "Expected one archive for $Name."}
    Copy-Item -LiteralPath $files[0].FullName -Destination "$Out/$Name.zip"
}
$tag=[Guid]::NewGuid().ToString('N')
$project=Join-Path $Out 'PlayerFlow'
Invoke-Author @('new',$project,'--template','mod','--id','fixture.player-flow')
$source=[IO.File]::ReadAllText("$PSScriptRoot/Plugin.cs").Replace('__TEST_SESSION__',$tag)
[IO.File]::WriteAllText("$project/Plugin.cs",$source)
$manifest=Get-Content -LiteralPath "$project/plugin.json" -Raw | ConvertFrom-Json
$manifest.requiredCapabilities=@('riz.packages.catalog','riz.services','riz.content.local.catalog',
    'riz.navigation.menu','riz.lifecycle.observe','riz.game-resources','riz.targets','riz.mutations')
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$project/plugin.json"
New-Archive $project 'flow'
$sample=Join-Path $Out 'InboxSample'
Invoke-Author @('new',$sample,'--template','mod','--id','fixture.inbox-sample')
New-Archive $sample 'first'
$metadata=Get-Content -LiteralPath "$sample/plugin.json" -Raw | ConvertFrom-Json
if ($metadata.version -cne '0.1.0') {throw 'Unexpected template version.'}
$metadata.version='0.2.0'
$metadata | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$sample/plugin.json"
$file="$sample/InboxSample.csproj"
[IO.File]::WriteAllText($file,[IO.File]::ReadAllText($file).Replace('<Version>0.1.0</Version>','<Version>0.2.0</Version>'))
New-Archive $sample 'second'
foreach ($color in 'cyan','pink') {
    $theme=Join-Path $Out "flow-$color"
    Invoke-Author @('new',$theme,'--template','theme')
    $settings=Get-Content "$theme/theme.json" -Raw|ConvertFrom-Json
    $settings.color=if ($color -ceq 'cyan') {'#00FFFF'} else {'#FF00FF'}
    if ($settings.id -cne "flow-$color" -or !$settings.menuButtons) {throw 'Unexpected template theme.'}
    $settings |ConvertTo-Json -Depth 6|Set-Content "$theme/theme.json"
    New-Archive $theme $color
}
$zips=@(foreach ($name in 'flow','first','second','cyan','pink') {
    [ordered]@{name=$name;sha256=(Get-FileHash -LiteralPath "$Out/$name.zip").Hash}
})
[ordered]@{tag=$tag;archives=$zips;sourceSha256=(Get-FileHash "$PSScriptRoot/Plugin.cs").Hash} |
    ConvertTo-Json -Depth 4 | Set-Content "$Out/fixtures.json"
Write-Output 'PASS Player content fixtures built from Creator.'
