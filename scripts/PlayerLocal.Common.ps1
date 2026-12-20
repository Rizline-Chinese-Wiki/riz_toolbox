#requires -Version 7.2
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Toolchain.Common.ps1')
. (Join-Path $PSScriptRoot 'EngineTransportPackage.Common.ps1')

# An opt-in for maintainers who can verify the host images locally. A normal
# CI build never consumes a private game image or packages a partial profile.
function Get-PlayerLocalCandidate([string]$RepoRoot, [string]$CandidateDirectory, [string]$GameDirectory, [string]$Basic) {
    $Basic = Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $Basic).Path -Directory
    $candidate = Get-EngineTransportProductionCandidatePackage (Resolve-Path -LiteralPath $CandidateDirectory).Path
    $game = Assert-EngineOrdinaryPath (Resolve-Path -LiteralPath $GameDirectory).Path -Directory
    if ($candidate.Target.BuildId -ne 27110683 -or !$candidate.Manifest.productionAdmissionGranted -or
        $candidate.Target.Hash -cne (Get-EnginePackageHash (Get-EnginePackageFile $game 'GameAssembly.dll'))) {
        throw 'LOCAL requires verified transport and matching Steam 27110683 game files.'
    }
    $runtime = 'BepInEx/plugins/RizToolbox'
    foreach ($item in $candidate.Manifest.files) {
        if ($item.path.StartsWith('BepInEx/RizToolbox/mods/')) { throw 'Expected a runtime-only LOCAL candidate.' }
    }
    foreach ($file in @("$runtime/RizToolbox.Sdk.dll","$runtime/profiles/steam-27110683.json")) {
        if ($candidate.Payload[$file] -cne (Get-EnginePackageHash (Get-EnginePackageFile $Basic $file))) {
            throw "LOCAL and ordinary builds must have the same SDK and profile: $file"
        }
    }

    # The existing package verifier binds the compiled modules to their exact
    # snapshot. A valid candidate from an older checkout is not a valid update.
    $snapshot = Read-EnginePackageJson (Get-EnginePackageFile $candidate.Root 'evidence/managed-source-snapshot.json')
    $frozen = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($row in $snapshot.snapshotFiles) {
        $path = $row.path.Replace('\','/')
        $start = $path.LastIndexOf('/source-snapshot/', [StringComparison]::Ordinal)
        if ($start -lt 0) { throw 'Unknown LOCAL source snapshot layout.' }
        $relative = $path.Substring($start + '/source-snapshot/'.Length)
        if ($relative.StartsWith('src/') -or $relative -cin @('Directory.Build.props','global.json','dependencies.lock.json')) {
            $frozen.Add($relative, $row.sha256)
        }
    }
    foreach ($path in Get-ChildItem -LiteralPath "$RepoRoot/src" -File -Recurse) {
        $name = [IO.Path]::GetRelativePath($RepoRoot,$path.FullName).Replace('\','/')
        if ($name -match '/(bin|obj)/' -or $path.Extension -notin @('.cs','.csproj','.json')) { continue }
        if (!$frozen.ContainsKey($name)) { throw "Missing LOCAL source input: $name" }
    }
    foreach ($name in @('Directory.Build.props','global.json','dependencies.lock.json')) {
        if (!$frozen.ContainsKey($name)) { throw "Missing LOCAL build input: $name" }
    }
    foreach ($row in $frozen.GetEnumerator()) {
        if ((Get-EnginePackageHash (Get-EnginePackageFile $RepoRoot $row.Key)) -cne $row.Value) {
            throw "LOCAL candidate was built from a different source: $($row.Key)"
        }
    }
    $null = Test-EngineTransportPackagePe $candidate.Root $game (Assert-RizPythonModules)
    return $candidate
}
