# Shared by the managed, mapped and partial-publication checks for the current Steam build.
# The supplied helper must be the exact output of the build that declared the two profiles.
function Get-VerifiedSteamHelper([string]$HelperDirectory,[string]$GameHash) {
    $helperDll = [IO.Path]::GetFullPath((Join-Path $HelperDirectory 'RizToolbox.JudgeContext.dll'))
    $build = Get-Content -LiteralPath (Join-Path $HelperDirectory 'native-manifest.json') -Raw | ConvertFrom-Json -AsHashtable
    $dllRow = @($build.files | Where-Object path -EQ $helperDll)
    if ($build['targetSteamBuildId'] -ne 27110683 -or $build['targetGameAssemblySha256'] -ne $GameHash -or
        $build.passed -ne $true -or $build.inputHashesUnchanged -ne $true -or
        $dllRow.Count -ne 1 -or (Get-FileHash -LiteralPath $helperDll -Algorithm SHA256).Hash -ne $dllRow[0].sha256) {
        throw 'Expected a matching Steam 27110683 production helper build receipt.'
    }
    if ($GameHash -cne '426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba' -or
        $build.publicationVersion -ne 7 -or $build.operationCount -ne 26 -or $build.expectedWrites -ne 64 -or
        @($build.generatedProfile).Count -ne 2) { throw 'Unexpected current Steam helper profile.' }
    return $build
}

function New-SteamFixtureProfile([string]$GameDll,[string]$Output,[hashtable]$Build) {
    $generated = Join-Path $Output 'local-profile'
    $python = Get-RizPythonPath
    & $python -B (Join-Path $PSScriptRoot 'generate-steam-27110683-first-install.py') --game-assembly $GameDll --output $generated | Out-Host
    if ($LASTEXITCODE) { throw 'Could not regenerate the fixed Steam 27110683 fixture profile.' }
    foreach ($name in 'Steam27110683FirstInstall.generated.h','Steam27110683TweenSource.generated.h') {
        $rows = @($Build.generatedProfile | Where-Object name -CEQ $name)
        $file = Get-Item -LiteralPath (Join-Path $generated $name) -ErrorAction Stop
        if ($rows.Count -ne 1 -or $file.Length -ne $rows[0].bytes -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $rows[0].sha256) {
            throw 'Regenerated profile differs from the native helper compilation inputs.'
        }
    }
    return "/DRIZ_FIRST_INSTALL_STEAM_27110683 /I`"$generated`" "
}
