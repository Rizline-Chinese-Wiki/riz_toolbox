#requires -Version 7.2
# Compare the second post-activation LevelList update in each SceneCycles round.
# These files identify the sampled Basic plugins, not the full installed inventory.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory, [switch]$Json)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BasicMenuSample.ps1')

function Read-SceneRows([string]$Name) {
    $path=(Resolve-Path -LiteralPath (Join-Path $Directory $Name)).ProviderPath
    $number=0
    # Close a rejected file immediately, even when validation fails mid-stream.
    $reader=[IO.StreamReader]::new($path,[Text.UTF8Encoding]::new($false,$true))
    try {
        while ($null -ne ($line=$reader.ReadLine())) {
            $number++
            try { $row=ConvertFrom-Json -InputObject $line -AsHashtable -NoEnumerate }
            catch { throw "Invalid JSON in $Name at row $number." }
            # Test-FrameworkSoak appends exactly one record per round, starting at 1.
            if ($row -isnot [Collections.IDictionary] -or $row['round'] -isnot [long] -or $row.round -ne $number) {
                throw "Missing, repeated or out-of-order round in $Name at row $number."
            }
            $row
        }
    } finally { $reader.Dispose() }
}

# A missing Pause request is normal when the game paused on focus loss.
# Use the observed transitions, recorded independently of the command receipt.
function Assert-ReturnedToMenu($Scene) {
    $events=$Scene['changes']
    if ($events -isnot [array] -or $events.Count -lt 4) { throw "Missing lifecycle at round $($Scene.round)." }
    $revision=$events[0]['Revision']
    if ($revision -isnot [long] -or $revision -lt 1) { throw "Invalid lifecycle revision at round $($Scene.round)." }
    foreach ($change in $events) {
        if ($change['Revision'] -isnot [long] -or $change.Revision -ne $revision -or
            $change['SceneGeneration'] -isnot [long] -or $change['kind'] -isnot [string]) {
            throw "Incomplete lifecycle at round $($Scene.round)."
        }
        $revision++
    }
    $steps=@($events | Where-Object { $_.kind -cin 'RunStarted','Paused','RunEnded','SceneChanged' })
    if (($steps.kind -join ',') -cne 'RunStarted,Paused,RunEnded,SceneChanged' -or
        $steps[0].SceneGeneration -ne $Scene.level -or $steps[1].SceneGeneration -ne $Scene.level -or
        $steps[2].SceneGeneration -ne $Scene.level -or $steps[3].SceneGeneration -ne $Scene.menu -or
        $steps[2]['source'] -cne 'VerifiedCallback' -or $steps[2]['endReason'] -cne 'Aborted') {
        throw "Expected one observed start, pause and original return at round $($Scene.round)."
    }
}

$scenes=@(Read-SceneRows 'scenes.ndjson')
$menus=@(Read-SceneRows 'menu-samples.ndjson')
if (!$scenes.Count -or $scenes.Count -ne $menus.Count) { throw 'Expected matching nonempty scene and menu rounds.' }
$metrics='managedBytes','privateBytes','workingSetBytes','handleCount'
$cumulative='totalAllocatedBytes','gen0Collections','gen1Collections','gen2Collections'
$runs=[Collections.Generic.HashSet[string]]::new()
$groups=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$previous=$plugins=$owned=$null
$lastMenu=0
foreach ($scene in $scenes) {
    $round=$scene.round
    $menu=$menus[$round-1]
    if ($scene['chart'] -isnot [string] -or $scene.chart -cnotmatch '^chart\.[a-zA-Z0-9_.-]+\.EZ\z' -or
        $scene['run'] -isnot [string] -or $scene.run -cnotmatch '^[0-9a-f]{32}\z' -or !$runs.Add($scene.run) -or
        $scene['level'] -isnot [long] -or $scene.level -le $lastMenu -or
        $scene['menu'] -isnot [long] -or $scene.menu -le $scene.level) {
        throw "Invalid chart, repeated run or invalid scene sequence at round $round."
    }
    if ($round -gt 2 -and $scene.chart -cne $scenes[$round-3].chart) {throw "Unexpected chart rotation at round $round."}
    Assert-ReturnedToMenu $scene
    $lastMenu=$scene.menu
    foreach ($stage in 'activated','first','second') {
        $sample=$menu[$stage]
        if ($sample -isnot [Collections.IDictionary] -or $sample['generation'] -isnot [long] -or
            $sample.generation -ne $scene.menu -or $sample['collector'] -isnot [string] -or
            $sample.collector -cnotmatch '^[0-9a-f]{32}\z' -or $sample['process'] -isnot [Collections.IDictionary] -or
            $sample['frames'] -isnot [Collections.IDictionary] -or !$sample.frames.Count -or
            $sample['revision'] -isnot [long] -or $sample.revision -le 0 -or $sample['tick'] -isnot [long] -or $sample.tick -le 0) {
            throw "Incomplete or mismatched $stage sample at round $round."
        }
        if ($sample['captured'] -isnot [datetime] -and $sample['captured'] -isnot [datetimeoffset] -and
            ($sample['captured'] -isnot [string] -or $sample.captured -cnotmatch '^\d{4}-\d\d-\d\dT.*(Z|[+-]\d\d:\d\d)$')) {
            throw "Invalid capture time at round $round."
        }
        $sample.captured=[datetimeoffset]$sample.captured
        $ids=@($sample.frames.Keys | Sort-Object -CaseSensitive)
        if (!$previous) { $plugins=$ids; $owned=$scene['owned'] }
        if (($ids -join ',') -cne ($plugins -join ',') -or $sample['owned'] -isnot [string] -or $scene['owned'] -isnot [string] -or
            ($sample.owned -split ',').Count -ne $ids.Count -or $sample.owned -cnotmatch '^[1-9]\d*/\d+/\d+(,[1-9]\d*/\d+/\d+)*\z' -or
            ($stage -eq 'second' -and $scene.owned -cne $sample.owned)) {
            throw "Sampled plugins or their settled resource counts changed at round $round."
        }
        $process=$sample.process
        foreach ($key in @('processId')+$metrics+$cumulative) {
            if ($process[$key] -isnot [long] -or $process[$key] -lt 0 -or
                ($stage -eq 'second' -and ($scene['process'] -isnot [Collections.IDictionary] -or
                    $scene.process[$key] -isnot [long] -or $scene.process[$key] -ne $process[$key]))) {
                throw "Missing, invalid or mismatched $key at round $round."
            }
        }
        if ($process.processId -le 0 -or $process.processId -gt [int]::MaxValue) { throw "Invalid PID at round $round." }
        if ($previous) {
            if ($stage -eq 'activated' -and ($sample.collector -cne $previous.collector -or
                $process.processId -ne $previous.process.processId -or $sample.revision -le $previous.revision -or
                $sample.tick -le $previous.tick -or $sample.captured -le $previous.captured)) {
                throw "Session changed or sample did not advance at round $round."
            }
            foreach ($key in $cumulative) {
                if ($process[$key] -lt $previous.process[$key]) { throw "Counter reset for $key at round $round." }
            }
        }
        foreach ($id in $ids) {
            if ($id -cnotmatch '^[A-Za-z0-9_.-]+\z' -or $sample.frames[$id] -isnot [long] -or $sample.frames[$id] -lt 0) {
                throw "Missing or stalled plugin frames at round $round."
            }
        }
        $previous=$sample
    }
    # Apply the same timing, frame and ownership checks as the collecting test.
    if (!(Test-BasicMenuProgress $menu.activated $menu.first)) { throw "Missing first update at round $round." }
    Assert-BasicMenuOwnership $menu.first $menu.second $owned
    if (!$groups.ContainsKey($scene.chart)) { $groups[$scene.chart]=[Collections.Generic.List[object]]::new() }
    $groups[$scene.chart].Add($scene)
}

if ($groups.Count -lt 2) { throw 'Expected at least two different charts in SceneCycles.' }
$charts=@(foreach ($chart in $groups.Keys) {
    $points=$groups[$chart]
    if ($points.Count -lt 2) { throw "Need two comparable rounds for $chart." }
    $first=$points[0].process
    $last=$points[-1].process
    $item=[ordered]@{chart=$chart;rounds=$points.Count;firstRound=$points[0].round;lastRound=$points[-1].round}
    foreach ($key in $metrics) {
        $peak=$first[$key]
        foreach ($point in $points) { $peak=[Math]::Max($peak,$point.process[$key]) }
        $item[$key]=[ordered]@{first=$first[$key];last=$last[$key];delta=$last[$key]-$first[$key];peak=$peak}
    }
    # Allocation and collection counts span the whole process between the two samples.
    $item.allocatedBytesDelta=$last.totalAllocatedBytes-$first.totalAllocatedBytes
    $item.gcCollections=[ordered]@{gen0=$last.gen0Collections-$first.gen0Collections
        gen1=$last.gen1Collections-$first.gen1Collections;gen2=$last.gen2Collections-$first.gen2Collections}
    $item
})
if ($Json) {
    [ordered]@{processId=$previous.process.processId;collector=$previous.collector;rounds=$scenes.Count
        plugins=$plugins;owned=$owned;charts=$charts} | ConvertTo-Json -Depth 5
    return
}
$labels=@{managedBytes='托管内存（字节）';privateBytes='私有内存（字节）';workingSetBytes='工作集（字节）';handleCount='句柄数'}
"返回选曲页后第二次更新的快照  共 $($scenes.Count) 轮  PID $($previous.process.processId)  采集器 $($previous.collector)"
"采样模组  $($plugins -join ', ')  按顺序列出作用域/持有资源/缓存服务视图  $owned"
'分配量与 GC 次数包含同一进程在首末轮之间的其他曲目，区间可能重叠。'
foreach ($item in $charts) {
    "$($item.chart)  共 $($item.rounds) 轮  首末轮 $($item.firstRound) → $($item.lastRound)"
    foreach ($key in $metrics) {
        $m=$item[$key]
        '  {0}  {1:N0} → {2:N0}  变化 {3:N0}  采样峰值 {4:N0}' -f $labels[$key],$m.first,$m.last,$m.delta,$m.peak
    }
    $gc=$item.gcCollections
    '  区间内进程累计分配 {0:N0} 字节  GC 0/1/2 代次数 {1}/{2}/{3}' -f $item.allocatedBytesDelta,$gc.gen0,$gc.gen1,$gc.gen2
}
