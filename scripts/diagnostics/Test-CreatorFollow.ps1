#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$KitDirectory,
    [Parameter(Mandatory)][string]$BepDirectory,
    [Parameter(Mandatory)][string]$ObserverPackage,
    [Parameter(Mandatory)][string]$CompanionProject,
    [Parameter(Mandatory)][string]$TimingProject,
    [Parameter(Mandatory)][string]$Recording,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
$game = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$data = Join-Path $game 'BepInEx/RizToolbox'
$session = Join-Path $data 'diagnostics/sample-diagnostics'
$null = [IO.Directory]::CreateDirectory($session)
$cli = Join-Path $KitDirectory 'tools/creator/riz.dll'
$first = Join-Path $session 'events-000001.jsonl'
$last = Join-Path $session 'events-000002.jsonl'
Copy-Item -LiteralPath (Join-Path $Recording 'session.json') -Destination $session
$rows = [IO.File]::ReadAllLines((Join-Path $Recording 'events-000001.jsonl'))
$rest = [IO.File]::ReadAllLines((Join-Path $Recording 'events-000002.jsonl'))
$early = [Text.Encoding]::UTF8.GetBytes(($rows[0..1] -join "`n") + "`n")
$start = [Text.Encoding]::UTF8.GetBytes(($rows[2..3] -join "`n").Replace('local/song-easy','local/歌曲') + "`n")
$finish = [Text.Encoding]::UTF8.GetBytes(($rest -join "`n").Replace('local/song-easy','local/歌曲') + "`n")
$cut = [Array]::IndexOf($start,[byte]0xe6) + 1
if ($cut -lt 2) {throw 'Missing multi-byte test marker.'}
$lockFile = Join-Path $session 'session.lock'
$a = '2'*32
$b = '3'*32
$be = @('dev',$ObserverPackage,'--from',$BepDirectory,'--follow',$game,'--with',$CompanionProject)
$sdk = @('dev',$TimingProject,'--follow',$game)
function Set-TestStatus([string]$Mode, [bool]$Stopped = $false) {
    $state = @{stopped=$Stopped;runtime=@{IsValid=$true;Mode=$Mode;EnableProofPlugins=$false}
        diagnostics=@{SessionId='sample-diagnostics';DirectoryPath='ignored'}}
    [IO.File]::WriteAllText((Join-Path $data 'status.json'), ($state | ConvertTo-Json -Compress))
}
function Open-Events([string]$Path) {
    return [IO.File]::Open($Path,[IO.FileMode]::Create,[IO.FileAccess]::Write,([IO.FileShare]::Read -bor [IO.FileShare]::Delete))
}
function Test-Rejection([string[]]$Arguments,[string]$Expected) {
    $PSNativeCommandUseErrorActionPreference = $false
    $output = (& dotnet $cli @Arguments 2>&1) -join "`n"
    if (!$LASTEXITCODE -or !$output.Contains($Expected) -or $output -match 'Loaded be\.789|Loaded SDK mod|My observer started|Replayed ') {
        throw "Expected refusal $Expected. $output"
    }
}
function Invoke-FollowCase([string]$Name,[string[]]$Arguments,[string]$Ready,[string[]]$Expected,[switch]$Corrupt) {
    $log = [Text.StringBuilder]::new()
    $p = [Diagnostics.Process]::new()
    $p.StartInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $p.StartInfo.UseShellExecute = $false
    $p.StartInfo.CreateNoWindow = $true
    $p.StartInfo.RedirectStandardOutput = $true
    $p.StartInfo.RedirectStandardError = $true
    foreach ($part in @($cli)+$Arguments) { $p.StartInfo.ArgumentList.Add($part) }
    $writer = $lock = $null
    $started = $false
    function Wait-Message([string]$Message) {
        $limit = [DateTime]::UtcNow.AddMinutes(3)
        while ([DateTime]::UtcNow -lt $limit) {
            $line = $p.StandardOutput.ReadLineAsync()
            if (!$line.Wait([TimeSpan]::FromMinutes(3)) -or $null -eq $line.Result) { break }
            $null = $log.AppendLine($line.Result)
            if ($line.Result.Contains($Message)) { return }
        }
        if ($errors.IsCompletedSuccessfully) { $null = $log.Append($errors.Result) }
        throw "Did not see $Message. $log"
    }
    try {
        if (Test-Path -LiteralPath $last) { Remove-Item -LiteralPath $last }
        $lock = [IO.File]::Open($lockFile,'Create','ReadWrite','Read')
        $writer = Open-Events $first
        $writer.Write($early,0,$early.Length)
        $writer.Flush()
        $started = $p.Start()
        $errors = $p.StandardError.ReadToEndAsync()
        Wait-Message $Ready
        $writer.Write($start,0,$cut)
        $writer.Flush()
        # Let at least one read end inside a UTF-8 character.
        if ($p.WaitForExit(850)) { throw "Stopped on a partial line. $log" }
        $writer.Write($start,$cut,$start.Length-$cut)
        $writer.Flush()
        if ($Name -ne 'sdk') { Wait-Message "My observer started $a" }
        $writer.Dispose()
        $writer = Open-Events $last
        if ($Corrupt) {
            $wrong = [Text.Encoding]::UTF8.GetBytes(($rest[0].Replace('sample-diagnostics','other-session')+"`n"))
            $writer.Write($wrong,0,$wrong.Length)
        } else {
            $writer.Write($finish,0,$finish.Length)
        }
        $writer.Dispose()
        $lock.Dispose()
        $tail = $p.StandardOutput.ReadToEndAsync()
        if (!$p.WaitForExit(180000)) {throw "Did not stop after writer exit. $log"}
        $null = $log.Append($tail.GetAwaiter().GetResult()).Append($errors.GetAwaiter().GetResult())
        $text = $log.ToString()
        if (($p.ExitCode -eq 0) -eq $Corrupt.IsPresent -or $text -match 'do-not-forward|synthetic runs|Replayed ' -or
            ($Corrupt -and $text.Contains("My observer finished $a"))) {throw "Unexpected exit $($p.ExitCode). $text"}
        foreach ($part in $Expected) {
            if ([regex]::Matches($text,[regex]::Escape($part)).Count -ne 1) {throw "Missing or repeated $part. $text"}
        }
    } finally {
        if ($writer) { $writer.Dispose() }
        if ($lock) { $lock.Dispose() }
        if ($started -and !$p.HasExited -and !$p.WaitForExit(60000)) { $p.Kill($true); $p.WaitForExit() }
        $p.Dispose()
    }
}

Set-TestStatus 'Standard'
$end = 'Observed 8 events, 2 starts and 2 results. Observer stopped.'
Invoke-FollowCase 'pair' $be 'Loaded be.789:' @($end,"My observer started $a","My observer finished ${a}: 345678",
    "SDK finished ${a}: 345678","SDK started $b","My observer finished ${b}: 98765",'Scene 5 RizToolbox.LocalRetry')
Test-Rejection $sdk 'Session already closed'
Set-TestStatus 'Developer'
Invoke-FollowCase 'sdk' $sdk 'Loaded SDK mod:' @($end,"[$a] result: Fast 5    Late 3","[$b] LOCAL: 本局未采集到判定数据")
Invoke-FollowCase 'mixed' $be 'Loaded be.789:' @('Mixed sessions or repeated event sequence') -Corrupt
Test-Rejection ($sdk + @('--offline')) 'separately from'
Set-TestStatus 'Developer' $true
Test-Rejection $be 'active Player session'
if ((Test-Path (Join-Path $data 'mods')) -or (Test-Path (Join-Path $data 'commands'))) {throw 'Unexpected deployment.'}
"PASS Creator follow (6 checks), shared writer, split character, rotation, stop and session change"
