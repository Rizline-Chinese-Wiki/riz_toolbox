#requires -Version 7.2
# Offline fixtures in the two formats written by Test-FrameworkSoak -Scenario SceneCycles.
param([string]$ReportPath=(Join-Path $PSScriptRoot 'Get-SceneResourceReport.ps1'))
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$owned='2/7/3,1/4/2,2/6/3'
$collector='a'*32
$directory=Join-Path ([IO.Path]::GetTempPath()) ('scene-report-'+[guid]::NewGuid().ToString('N'))

function New-MenuSample([int]$Round,[int]$Phase) {
    $n=3*$Round+$Phase
    # Deliberately higher before settling. Neither earlier sample belongs in the peaks.
    $size=if ($Phase -eq 2) { @(120,350,165,300,100,370)[$Round-1] } else { 1000 }
    @{
        revision=$n;tick=100*$n;collector=$collector;captured=[DateTimeOffset]::UnixEpoch.AddSeconds(2*$n)
        generation=2*$Round+1;owned=if ($Phase) {$owned} else {'1/1/0,1/1/0,1/1/0'}
        frames=@{'basic.quick-panel'=$n;'basic.song-scores'=2*$n;'basic.theme'=3*$n}
        process=@{
            processId=321;managedBytes=$size;privateBytes=5000000000L+2*$size
            workingSetBytes=3000000000L+$size;handleCount=10+$size;totalAllocatedBytes=9000000000L+100*$n
            gen0Collections=3*$n;gen1Collections=2*$n;gen2Collections=$n
        }
    }
}

function Write-SceneFixture([scriptblock]$Change) {
    $menus=@(foreach ($i in 1..6) {
        @{round=$i;activated=New-MenuSample $i 0;first=New-MenuSample $i 1;second=New-MenuSample $i 2}
    })
    $scenes=@(foreach ($row in $menus) {
        $i=$row.round
        $level=2*$i
        $changes=@(
            @{Revision=5*$i;SceneGeneration=$level;kind='RunStarted'}
            @{Revision=5*$i+1;SceneGeneration=$level;kind='SnapshotChanged'}
            @{Revision=5*$i+2;SceneGeneration=$level;kind='Paused'}
            @{Revision=5*$i+3;SceneGeneration=$level;kind='RunEnded';source='VerifiedCallback';endReason='Aborted'}
            @{Revision=5*$i+4;SceneGeneration=$level+1;kind='SceneChanged'}
        )
        @{round=$i;changes=$changes;pauseRequested=$false;chart=if ($i%2) {'chart.A.EZ'} else {'chart.B.EZ'};run=$i.ToString('x32')
          level=2*$i;menu=$row.second.generation;owned=$owned;process=$row.second.process.Clone()}
    })
    if ($Change) { . $Change }
    $menus | ForEach-Object { ConvertTo-Json $_ -Depth 8 -Compress } | Set-Content -LiteralPath "$directory/menu-samples.ndjson"
    $scenes | ForEach-Object { ConvertTo-Json $_ -Depth 8 -Compress } | Set-Content -LiteralPath "$directory/scenes.ndjson"
}

function Assert-Rejected([string]$Name,[scriptblock]$Change) {
    Write-SceneFixture $Change
    try { $null=& $ReportPath -Directory $directory -Json } catch { return }
    throw "Accepted invalid scene measurements: $Name."
}

$null=New-Item -ItemType Directory -Path $directory
try {
    Write-SceneFixture
    $report=& $ReportPath -Directory $directory -Json | ConvertFrom-Json
    if ($report.processId -ne 321 -or $report.collector -cne $collector -or $report.rounds -ne 6 -or
        $report.owned -cne $owned -or ($report.plugins -join ',') -cne 'basic.quick-panel,basic.song-scores,basic.theme' -or
        $report.charts.Count -ne 2) {throw 'Lost the process, collector, ownership or chart grouping.'}
    $a=$report.charts | Where-Object chart -CEQ 'chart.A.EZ'
    $b=$report.charts | Where-Object chart -CEQ 'chart.B.EZ'
    if ($a.rounds -ne 3 -or $a.firstRound -ne 1 -or $a.lastRound -ne 5 -or $b.rounds -ne 3 -or
        $b.firstRound -ne 2 -or $b.lastRound -ne 6 -or $b.managedBytes.delta -ne 20 -or
        $a.managedBytes.first -ne 120 -or $a.managedBytes.last -ne 100 -or $a.managedBytes.delta -ne -20 -or
        $a.managedBytes.peak -ne 165 -or $a.privateBytes.delta -ne -40 -or $a.workingSetBytes.peak -ne 3000000165L -or
        $a.handleCount.last -ne 110 -or $a.allocatedBytesDelta -ne 1200 -or $a.gcCollections.gen0 -ne 36 -or
        $a.gcCollections.gen1 -ne 24 -or $a.gcCollections.gen2 -ne 12) {throw 'Wrong same-chart endpoints, peak or GC delta.'}

    $display=(& $ReportPath -Directory $directory) -join [Environment]::NewLine
    if (!$display.Contains('chart.A.EZ') -or !$display.Contains('chart.B.EZ') -or !$display.Contains('GC')) {
        throw 'Incomplete human-readable resource report.'
    }
    Assert-Rejected 'missing pause' { $scenes[2].changes[2].kind='SnapshotChanged' }
    Assert-Rejected 'unverified back' { $scenes[2].changes[3].source='SampledGameState' }
    Assert-Rejected 'play finished instead of returned' { $scenes[2].changes[3].endReason='Completed' }
    Assert-Rejected 'wrong return generation' { $scenes[2].changes[4].SceneGeneration++ }
    Assert-Rejected 'gap in revisions' { $scenes[2].changes[3].Revision++ }
    Assert-Rejected 'interleaved songs' { $scenes[2].chart=$scenes[1].chart }
    Assert-Rejected 'single chart' { foreach ($row in $scenes) { $row.chart='chart.A.EZ' } }
    Assert-Rejected 'unrepeated chart' { $scenes[-1].chart='chart.C.EZ' }
    Assert-Rejected 'missing sample round' { $menus=$menus[0..4] }
    Assert-Rejected 'duplicate round' { $scenes[2].round=$menus[2].round=2 }
    Assert-Rejected 'duplicate run' { $scenes[2].run=$scenes[0].run }
    Assert-Rejected 'reused scene' { $scenes[2].level=$scenes[1].menu }
    Assert-Rejected 'wrong menu' { $menus[2].first.generation++ }
    Assert-Rejected 'only one second' { $menus[2].second.captured=$menus[2].first.captured.AddSeconds(1) }
    Assert-Rejected 'stalled frame' { $menus[2].second.frames['basic.theme']=$menus[2].first.frames['basic.theme'] }
    Assert-Rejected 'changed plugin' {
        $frames=$menus[2].first.frames
        $frames['basic.other']=$frames['basic.theme']
        $frames.Remove('basic.theme')
    }
    Assert-Rejected 'unsettled ownership' { $menus[2].first.owned=$menus[2].activated.owned }
    Assert-Rejected 'ownership drift' { $menus[2].first.owned=$menus[2].second.owned=$scenes[2].owned='2/8/3,1/4/2,2/6/3' }
    Assert-Rejected 'scene process mismatch' { $scenes[2].process.privateBytes++ }
    Assert-Rejected 'collector changed' { $menus[2].activated.collector='b'*32 }
    Assert-Rejected 'process changed' {
        $scenes[2].process.processId=$menus[2].activated.process.processId=$menus[2].first.process.processId=$menus[2].second.process.processId=322
    }
    Assert-Rejected 'GC reset' { $menus[2].activated.process.gen1Collections=0 }
    Assert-Rejected 'missing GC count' { $menus[2].first.process.Remove('gen2Collections') }
    'PASS same-chart scene resources, stable ownership, GC, process and round checks.'
}
finally {
    [IO.File]::Delete("$directory/menu-samples.ndjson")
    [IO.File]::Delete("$directory/scenes.ndjson")
    [IO.Directory]::Delete($directory)
}
