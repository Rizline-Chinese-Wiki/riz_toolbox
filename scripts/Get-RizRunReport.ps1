#requires -Version 7.2
# Read SDK sample reports from a running or closed host without sending any commands.
[CmdletBinding(DefaultParameterSetName='Game')]
param(
    [Parameter(Mandatory,ParameterSetName='Game')][string]$GameDirectory,
    [Parameter(Mandatory,ParameterSetName='File')][string]$LogPath,
    [ValidatePattern('^[a-f0-9]{32}$')][string]$RunId,
    [switch]$RequireClear, [switch]$RequireKeys, [switch]$Json
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$fromGame=$PSCmdlet.ParameterSetName -eq 'Game'
if ($fromGame) {
    $log=Join-Path $GameDirectory 'BepInEx/RizToolbox/toolbox.log'
    $files=@("$log.3","$log.2","$log.1",$log) | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf}
    if (!(Test-Path -LiteralPath $log -PathType Leaf)) {throw "Missing toolbox.log under $GameDirectory."}
} else {
    $files=@($LogPath)
}

# Keep only the current session and the small subset used by the report.
# Share deletion so rotating logs never wait for this reader.
$rows=[Collections.Generic.List[string]]::new()
$session=$false
foreach ($file in $files) {
    $path=(Resolve-Path -LiteralPath $file).ProviderPath
    $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
    try {
        $reader=[IO.StreamReader]::new($stream)
        try {
            while ($null -ne ($text=$reader.ReadLine())) {
                if ($text -cmatch '^\S+ \[Info\] RizToolbox .* starting;') {
                    $session=$text -cmatch 'RizToolbox 0\.4\.0 starting; adapter profile steam-27110683; diagnostic session \S+\.'
                    $rows.Clear()
                } elseif ($text -cmatch '^\S+ \[Info\] (Observed game event game\.run\.(started|finished):|Observed lifecycle RunEnded:|\[sample\.(live-info|judgement-analysis|hook-monitor|play-keys)\])') {
                    $rows.Add($text)
                }
            }
        } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
if (!$session) {throw 'No complete 0.4.0 session header for Steam 27110683. Provide a log including startup.'}
$startPattern='game\.run\.started: RunStarted \{ RunId = (?<run>[a-f0-9]{32}), ChartId = (?<chart>chart\.[A-Za-z0-9_.-]+), SessionId = (?<session>[a-f0-9]{32}), Revision = (?<revision>\d+), SceneGeneration = (?<scene>\d+) \}\s*$'
$starts=@(for ($index=0;$index -lt $rows.Count;$index++) {
    if ($rows[$index] -cmatch $startPattern -and (!$RunId -or $RunId -ceq $Matches.run)) {
        [pscustomobject]@{index=$index;match=$Matches}
    }
})
if (!$starts.Count) {throw 'No matching official RunStarted in the latest session. Enable LiveInfo, HookMonitor and JudgementAnalysis before playing.'}
$selected=$starts[-1]
$start=$selected.match
$id=$start.run
if (@($starts | Where-Object {$_.match.run -ceq $id}).Count -ne 1) {throw 'Duplicate start for the selected run.'}
# Only the same session's registrations observed before this chart may count.
$lines=@(for ($i=0;$i -lt $rows.Count;$i++) {
    if ($rows[$i] -cmatch '\[sample\.play-keys\]') {
        if ($i -lt $selected.index) {$rows[$i]}
    } elseif ($i -ge $selected.index) { $rows[$i] }
})
$endPattern="Observed lifecycle RunEnded: session=$($start.session); revision=(\d+); sceneGeneration=(\d+); phase=Finished; run=$id;"
$ends=@($lines -cmatch $endPattern)
if ($ends.Count -ne 1) {throw 'Missing or duplicate RunEnded. Finish the chart or select another -RunId.'}
$end=[regex]::Match($ends[0],$endPattern)
$report=& "$PSScriptRoot/diagnostics/Measure-SampleResult.ps1" -Lines $lines -RunId $id -ChartId $start.chart -WithoutKeys:(!$RequireKeys)
if ($report.sessionId -cne $start.session -or $report.revision -le [long]$start.revision -or
    $report.sceneGeneration -lt [long]$start.scene -or $report.revision -ne [long]$end.Groups[1].Value -or
    $report.sceneGeneration -ne [long]$end.Groups[2].Value) {throw 'Start, lifecycle and result identities disagree.'}
if ($RequireClear -and (!$report.completed -or !$report.timed)) {throw 'A stock clear with measured timing is required.'}
if ($Json) { $report | ConvertTo-Json -Depth 5 } else { $report }
