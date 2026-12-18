#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DemoDirectory, [Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$scripts = Split-Path -Parent $PSScriptRoot
. (Join-Path $scripts 'Install.Common.ps1')
. (Join-Path $scripts 'EngineProductionPackage.Common.ps1')
. (Join-Path $scripts 'LocalLibraryPackage.Common.ps1')
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Use a fresh regression directory.' }
$null = [IO.Directory]::CreateDirectory($out)
$game = [IO.Directory]::CreateDirectory((Join-Path $out 'isolated copy')).FullName
$folder = Join-Path $out 'local-library'
$demo = (Resolve-Path -LiteralPath $DemoDirectory).Path
$items = @(Get-RizLocalLibraryPayload $demo)
if ($items.Count -ne 8) { throw 'Expected the eight author demo files.' }
Copy-Item -LiteralPath $demo -Destination $folder -Recurse
$receipt = Join-Path $out 'local-library.json'
$candidate = 'd' * 64
$manifestPath = Get-InstallTarget $game 'BepInEx\RizToolbox\installation.json'
$manifest = [pscustomobject]@{owner='riz_toolbox';gameRoot=$game;files=@();pending=@()}
$owned = @{}

function Save-TestLibraryReceipt {
    $data = New-RizLocalLibraryReceipt @(Get-RizLocalLibraryPayload $folder) $candidate
    $data | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $receipt -Encoding utf8
}
function Get-TestLibraryPlan {
    Get-RizLocalLibraryPlan $out $candidate $game $owned
}
function Expect-LibraryFailure([string]$Pattern, [scriptblock]$Action) {
    try { $null = & $Action }
    catch {
        if ($_.Exception.Message -notlike "*$Pattern*") { throw }
        return
    }
    throw "Expected rejection for $Pattern."
}

Save-TestLibraryReceipt
$first = Get-TestLibraryPlan
if ($first.Plan.Count -ne 8 -or $first.Preserved -or (Get-ChildItem $game -Force)) { throw 'Fresh plan wrote files or missed a library item.' }
Expect-LibraryFailure 'another package' { Get-RizLocalLibraryPlan $out ('e' * 64) $game $owned }
$proof = Read-EnginePackageJson $receipt
$proof.files = @($proof.files[7..0])
$proof | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $receipt -Encoding utf8
if ((Get-TestLibraryPlan).Plan.Count -ne 8) { throw 'Changing the file list order should not change the install.' }
$proof.files[1] = $proof.files[0]
$proof | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $receipt -Encoding utf8
Expect-LibraryFailure 'unexpected/duplicate file' { Get-TestLibraryPlan }
$proof.files = @($proof.files[1..7])
$proof | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $receipt -Encoding utf8
Expect-LibraryFailure 'file-list count differs' { Get-TestLibraryPlan }
Save-TestLibraryReceipt
$manual = $first.Plan | Where-Object path -clike '*\cover.png'
$custom = Join-Path $game $manual.path
$null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($custom))
[IO.File]::WriteAllText($custom,'my existing art')
Expect-LibraryFailure 'Existing LOCAL file differs' { Get-TestLibraryPlan }
if ([IO.File]::ReadAllText($custom) -cne 'my existing art') { throw 'Preflight changed manual content.' }
Copy-Item -LiteralPath $manual.source -Destination $custom -Force
$activation = Get-InstallTarget $game 'BepInEx\RizToolbox\activation.json'
[IO.File]::WriteAllText($activation,'{"schemaVersion":1,"data":[]}')
$before = Get-InstallHash $activation
$plan = Get-TestLibraryPlan
if ($plan.Preserved -ne 1 -or $plan.Plan.Count -ne 7) { throw 'Identical manual file was claimed.' }
Invoke-InstallTransaction $game $manifestPath $manifest $plan.Plan $owned
$manifest = Read-InstallManifest $game $manifestPath
$owned = Get-OwnedInstallFiles $manifest
if ($owned.Count -ne 7 -or $owned.ContainsKey($manual.path)) { throw 'Unexpected ownership.' }
$entry = $plan.Plan | Where-Object path -clike '*\chart.json'
$installed = Join-Path $game $entry.path
$original = Get-InstallHash $installed
[IO.File]::AppendAllText($entry.source," ")
Expect-LibraryFailure 'file hash mismatch' { Get-TestLibraryPlan }
Save-TestLibraryReceipt
$update = Get-TestLibraryPlan
Invoke-InstallTransaction $game $manifestPath $manifest $update.Plan $owned
if ((Get-InstallHash $installed) -eq $original -or (Get-InstallHash $installed) -ne (Get-InstallHash $entry.source)) {
    throw 'Unmodified owned content did not upgrade.'
}
$manifest = Read-InstallManifest $game $manifestPath
$owned = Get-OwnedInstallFiles $manifest
$repeat = Get-TestLibraryPlan
Invoke-InstallTransaction $game $manifestPath $manifest $repeat.Plan $owned
[IO.File]::AppendAllText($installed,"  ")
$edited = Get-InstallHash $installed
Expect-LibraryFailure 'Modified/unowned target' { Get-TestLibraryPlan }
$proof = Read-EnginePackageJson $receipt
$proof.files[0].path = '../outside.dll'
$proof | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $receipt -Encoding utf8
Expect-LibraryFailure 'unexpected/duplicate file' { Get-TestLibraryPlan }
Save-TestLibraryReceipt
[IO.File]::WriteAllText((Join-Path $folder 'extra.txt'), 'unexpected')
Expect-LibraryFailure 'unexpected package file' { Get-TestLibraryPlan }
$userFile = Join-Path ([IO.Path]::GetDirectoryName($custom)) 'user-chart.json'
[IO.File]::WriteAllText($userFile,'user song')
$null = & (Join-Path $scripts 'Uninstall.ps1') -GameDirectory $game
if ((Get-InstallHash $activation) -cne $before -or (Get-InstallHash $custom) -cne $manual.sha256 -or
    (Get-InstallHash $installed) -cne $edited -or [IO.File]::ReadAllText($userFile) -cne 'user song') {
    throw 'Uninstall changed a manual file, activation choice or user edit.'
}
foreach ($file in $repeat.Plan) {
    if ($file.path -cne $entry.path -and (Test-Path -LiteralPath (Join-Path $game $file.path))) {
        throw "Unchanged owned file remains: $($file.path)"
    }
}
Write-Output 'PASS embedded library preflight, content binding, upgrade, reinstall, manual ownership, activation preservation and removal'
