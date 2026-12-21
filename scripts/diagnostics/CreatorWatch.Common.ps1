#requires -Version 7.2
# A save after MSBuild has produced the DLL is deterministic. Do not rely on
# the editor winning a race against a compiler on a particular development PC.
function Initialize-EditorSaveFixture([string]$Project) {
    $file=Join-Path $Project 'Directory.Build.targets'
    $xml=@'
<Project>
  <Target Name="SaveNewerSource" AfterTargets="Build" Condition="Exists('obj/riz-next-save.txt')">
    <Copy SourceFiles="obj/riz-next-save.txt" DestinationFiles="Plugin.cs" />
    <Delete Files="obj/riz-next-save.txt" />
  </Target>
</Project>
'@
    $stream=[IO.File]::Open($file, 'CreateNew', 'Write', 'None')
    try { $stream.Write([Text.Encoding]::UTF8.GetBytes($xml)) }
    finally { $stream.Dispose() }
}

function Write-OverlappingEdits([string]$Project,[string]$Draft,[string]$Final) {
    [IO.File]::WriteAllText((Join-Path $Project 'obj/riz-next-save.txt'),$Final)
    [IO.File]::WriteAllText((Join-Path $Project 'Plugin.cs'),$Draft)
}

function Start-CreatorWatch([string]$Cli,[string]$Project,[string[]]$Options,[string]$Sentinel) {
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    if ($Sentinel) { $start.Environment['RIZ_GAME'] = $Sentinel }
    foreach ($a in (@($Cli,'dev',$Project) + $Options)) { $start.ArgumentList.Add($a) }
    [Diagnostics.Process]::Start($start)
}

function Read-CreatorCycle([Diagnostics.Process]$Watcher) {
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    $output = [Collections.Generic.List[string]]::new()
    while ($true) {
        $line = $Watcher.StandardOutput.ReadLineAsync()
        $remaining = $deadline - [DateTime]::UtcNow
        if ($remaining.TotalSeconds -le 0 -or !$line.Wait($remaining) -or $null -eq $line.Result) {
            throw "Creator watcher did not finish a cycle. $($output -join ' ')"
        }
        if ($line.Result.StartsWith('Watching source changes.')) { return ($output -join [Environment]::NewLine) }
        $output.Add($line.Result)
    }
}
